using System.Security.Cryptography;
using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.Services;
using EsyaTicketing.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Controllers;

public class AdminController(
    AppDbContext db, UserManager<ApplicationUser> users, ICurrentUser me, AuditService audit) : Controller
{
    // ================================================================== clients (Esyasoft Admin)
    [Authorize(Policy = Policies.EsyAdmin)]
    public async Task<IActionResult> Clients() =>
        View(await db.Clients.AsNoTracking().Include(c => c.Users).OrderBy(c => c.Name).ToListAsync());

    [Authorize(Policy = Policies.EsyAdmin), HttpGet]
    public async Task<IActionResult> ClientForm(int? id)
    {
        if (id is null) return View(new ClientFormVm());
        var c = await db.Clients.FindAsync(id);
        if (c is null) return NotFound();
        return View(new ClientFormVm { Id = c.Id, Name = c.Name, Code = c.Code, ContactEmail = c.ContactEmail, IsActive = c.IsActive });
    }

    [Authorize(Policy = Policies.EsyAdmin), HttpPost]
    public async Task<IActionResult> ClientForm(ClientFormVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var code = vm.Code.Trim().ToUpperInvariant();
        if (await db.Clients.AnyAsync(c => c.Code == code && c.Id != vm.Id))
        {
            ModelState.AddModelError(nameof(vm.Code), "That client code is already in use.");
            return View(vm);
        }
        Client? c;
        if (vm.Id is null) { c = new Client(); db.Clients.Add(c); }
        else { c = await db.Clients.FindAsync(vm.Id); if (c is null) return NotFound(); }
        c.Name = vm.Name.Trim(); c.Code = code; c.ContactEmail = vm.ContactEmail?.Trim(); c.IsActive = vm.IsActive;
        audit.Add(vm.Id is null ? "ClientCreated" : "ClientUpdated", "Client", code);
        await db.SaveChangesAsync();
        TempData["Success"] = "Client saved.";
        return RedirectToAction(nameof(Clients));
    }

    // ================================================================== users (Esyasoft Admin + Client Admin for own client)
    [Authorize(Policy = Policies.ManageUsers)]
    public async Task<IActionResult> Users()
    {
        var q = db.Users.AsNoTracking().Include(u => u.Client).AsQueryable();
        if (me.IsClientSide) q = q.Where(u => u.ClientId == me.ClientId);   // client admins only ever see their own people
        var list = await q.OrderBy(u => u.UserType).ThenBy(u => u.FullName).ToListAsync();

        var items = new List<UserListItem>();
        foreach (var u in list)
            items.Add(new UserListItem { User = u, Role = (await users.GetRolesAsync(u)).FirstOrDefault() ?? "" });
        return View(items);
    }

    [Authorize(Policy = Policies.ManageUsers), HttpGet]
    public async Task<IActionResult> UserForm(int? id)
    {
        await LoadUserFormLists();
        if (id is null) return View(new UserFormVm { ClientId = me.IsClientSide ? me.ClientId : null });
        var u = await FindManagedUser(id.Value);
        if (u is null) return NotFound();
        return View(new UserFormVm
        {
            Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", Phone = u.PhoneNumber, Designation = u.Designation,
            Role = (await users.GetRolesAsync(u)).FirstOrDefault() ?? Roles.ClientUser,
            ClientId = u.ClientId, CanAccessVapt = u.CanAccessVapt, IsActive = u.IsActive
        });
    }

    [Authorize(Policy = Policies.ManageUsers), HttpPost]
    public async Task<IActionResult> UserForm(UserFormVm vm)
    {
        await LoadUserFormLists();

        // Role / tenant rules, enforced server-side.
        var allowedRoles = me.IsClientSide ? Roles.ClientRoles : Roles.All;
        if (!allowedRoles.Contains(vm.Role)) ModelState.AddModelError(nameof(vm.Role), "You cannot assign that role.");
        var isClientRole = Roles.ClientRoles.Contains(vm.Role);
        var clientId = me.IsClientSide ? me.ClientId : (isClientRole ? vm.ClientId : null);
        if (isClientRole && clientId is null) ModelState.AddModelError(nameof(vm.ClientId), "Select a client for client-side users.");
        if (!ModelState.IsValid) return View(vm);

        var type = isClientRole ? UserType.Client : UserType.Esyasoft;
        var email = vm.Email.Trim();

        if (vm.Id is null)
        {
            if (await users.FindByEmailAsync(email) is not null)
            {
                ModelState.AddModelError(nameof(vm.Email), "A user with that email already exists.");
                return View(vm);
            }
            var user = new ApplicationUser
            {
                UserName = email, Email = email, EmailConfirmed = true, FullName = vm.FullName.Trim(), PhoneNumber = vm.Phone,
                Designation = vm.Designation, UserType = type, ClientId = clientId, CanAccessVapt = vm.CanAccessVapt,
                IsActive = true, MustChangePassword = true
            };
            var temp = TempPassword();
            var created = await users.CreateAsync(user, temp);
            if (!created.Succeeded)
            {
                foreach (var e in created.Errors) ModelState.AddModelError("", e.Description);
                return View(vm);
            }
            await users.AddToRoleAsync(user, vm.Role);
            await audit.LogAsync("UserCreated", "User", user.Id.ToString(), $"{email} / {vm.Role}");
            // Shown once, on this response only (not stored in TempData / cookies).
            return View("TempPassword", new TempPasswordVm { Email = email, TempPassword = temp, Heading = "User created" });
        }

        var existing = await FindManagedUser(vm.Id.Value);
        if (existing is null) return NotFound();
        if (existing.Id == me.UserId && (!vm.IsActive || vm.Role != (await users.GetRolesAsync(existing)).FirstOrDefault()))
        {
            ModelState.AddModelError("", "You cannot deactivate yourself or change your own role.");
            return View(vm);
        }
        existing.FullName = vm.FullName.Trim(); existing.PhoneNumber = vm.Phone; existing.Designation = vm.Designation;
        existing.CanAccessVapt = vm.CanAccessVapt; existing.UserType = type; existing.ClientId = clientId;
        existing.IsActive = vm.IsActive;
        existing.LockoutEnabled = true;
        existing.LockoutEnd = vm.IsActive ? null : DateTimeOffset.MaxValue;
        await users.UpdateAsync(existing);

        var currentRoles = await users.GetRolesAsync(existing);
        if (!currentRoles.Contains(vm.Role))
        {
            await users.RemoveFromRolesAsync(existing, currentRoles);
            await users.AddToRoleAsync(existing, vm.Role);
        }
        await users.UpdateSecurityStampAsync(existing);   // forces re-login so role / access changes apply immediately
        await audit.LogAsync("UserUpdated", "User", existing.Id.ToString(), $"{existing.Email} / {vm.Role} / active={vm.IsActive}");
        TempData["Success"] = "User saved.";
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Policy = Policies.ManageUsers), HttpPost]
    public async Task<IActionResult> ResetPassword(int id)
    {
        var u = await FindManagedUser(id);
        if (u is null) return NotFound();
        var temp = TempPassword();
        var token = await users.GeneratePasswordResetTokenAsync(u);
        var r = await users.ResetPasswordAsync(u, token, temp);
        if (!r.Succeeded) { TempData["Error"] = string.Join(" ", r.Errors.Select(e => e.Description)); return RedirectToAction(nameof(Users)); }
        u.MustChangePassword = true;
        await users.UpdateAsync(u);
        await audit.LogAsync("PasswordReset", "User", u.Id.ToString(), u.Email);
        return View("TempPassword", new TempPasswordVm { Email = u.Email ?? "", TempPassword = temp, Heading = "Password reset" });
    }

    // ================================================================== SLA policy (Esyasoft Admin)
    [Authorize(Policy = Policies.EsyAdmin), HttpGet]
    public async Task<IActionResult> Sla() => View(new SlaEditVm
    {
        Rows = (await db.SlaPolicies.OrderBy(p => p.Priority).ToListAsync())
            .Select(p => new SlaRow { Priority = p.Priority, FirstResponseMinutes = p.FirstResponseMinutes, ResolutionMinutes = p.ResolutionMinutes }).ToList()
    });

    [Authorize(Policy = Policies.EsyAdmin), HttpPost]
    public async Task<IActionResult> Sla(SlaEditVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        foreach (var row in vm.Rows)
        {
            var p = await db.SlaPolicies.FirstAsync(x => x.Priority == row.Priority);
            p.FirstResponseMinutes = row.FirstResponseMinutes; p.ResolutionMinutes = row.ResolutionMinutes;
        }
        audit.Add("SlaPolicyUpdated", "SlaPolicy");
        await db.SaveChangesAsync();
        TempData["Success"] = "SLA policy saved. It applies to new tickets and to tickets whose priority changes.";
        return RedirectToAction(nameof(Sla));
    }

    // ================================================================== catalog (Esyasoft Admin)
    [Authorize(Policy = Policies.EsyAdmin)]
    public async Task<IActionResult> Catalog() =>
        View(await db.Products.AsNoTracking().Include(p => p.Modules).OrderBy(p => p.Id).ToListAsync());

    [Authorize(Policy = Policies.EsyAdmin), HttpPost]
    public async Task<IActionResult> AddModule(int productId, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) { TempData["Error"] = "Enter a module name (max 100 characters)."; return RedirectToAction(nameof(Catalog)); }
        if (!await db.Products.AnyAsync(p => p.Id == productId)) return NotFound();
        if (await db.Modules.AnyAsync(m => m.ProductId == productId && m.Name == name)) { TempData["Error"] = "That module already exists."; return RedirectToAction(nameof(Catalog)); }
        db.Modules.Add(new ProductModule { ProductId = productId, Name = name });
        audit.Add("ModuleAdded", "Product", productId.ToString(), name);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Catalog));
    }

    // ================================================================== audit log (Esyasoft Admin)
    [Authorize(Policy = Policies.EsyAdmin)]
    public async Task<IActionResult> Audit(string? q, int page = 1)
    {
        const int size = 50;
        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(a => a.Action.Contains(term) || (a.UserName != null && a.UserName.Contains(term)) ||
                                     (a.EntityId != null && a.EntityId.Contains(term)) || (a.Detail != null && a.Detail.Contains(term)));
        }
        var total = await query.CountAsync();
        page = Math.Max(1, page);
        var items = await query.OrderByDescending(a => a.Id).Skip((page - 1) * size).Take(size).ToListAsync();
        ViewBag.Q = q;
        return View(new Pager<AuditLog> { Items = items, Page = page, PageSize = size, Total = total });
    }

    // ================================================================== helpers
    private async Task LoadUserFormLists()
    {
        ViewBag.Clients = await db.Clients.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync();
        ViewBag.Roles = me.IsClientSide ? Roles.ClientRoles : Roles.All;
    }

    /// <summary>Loads a user the current admin is allowed to manage (client admins: same client only).</summary>
    private async Task<ApplicationUser?> FindManagedUser(int id)
    {
        var u = await users.FindByIdAsync(id.ToString());
        if (u is null) return null;
        if (me.IsClientSide && u.ClientId != me.ClientId) return null;
        return u;
    }

    private static string TempPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnpqrstuvwxyz", digits = "23456789", symbols = "!@#$%*?";
        var all = upper + lower + digits + symbols;
        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)], lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)], symbols[RandomNumberGenerator.GetInt32(symbols.Length)]
        };
        while (chars.Count < 16) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray());
    }
}
