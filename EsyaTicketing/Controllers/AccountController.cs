using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.Services;
using EsyaTicketing.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Controllers;

public class AccountController(
    SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users, AppDbContext db, AuditService audit) : Controller
{
    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginVm { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost, EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        const string generic = "Invalid email or password.";
        var user = await db.Users.Include(u => u.Client).FirstOrDefaultAsync(u => u.NormalizedEmail == vm.Email.ToUpperInvariant());

        if (user is null || !user.IsActive || (user.Client is not null && !user.Client.IsActive))
        {
            await audit.LogAsync("LoginFailed", "User", null, vm.Email, actor: vm.Email);
            ModelState.AddModelError("", generic);
            return View(vm);
        }

        var result = await signIn.PasswordSignInAsync(user, vm.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            await audit.LogAsync("LoginSucceeded", "User", user.Id.ToString(), actor: user.FullName);
            if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));
            return !string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)
                ? LocalRedirect(vm.ReturnUrl)
                : RedirectToAction("Index", "Home");
        }

        await audit.LogAsync(result.IsLockedOut ? "LoginLockedOut" : "LoginFailed", "User", user.Id.ToString(), vm.Email, actor: vm.Email);
        ModelState.AddModelError("", result.IsLockedOut
            ? "Too many failed attempts. The account is temporarily locked."
            : generic);
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await audit.LogAsync("Logout", "User", User.Identity?.Name);
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordVm());

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var user = await users.GetUserAsync(User);
        if (user is null) return RedirectToAction(nameof(Login));

        var result = await users.ChangePasswordAsync(user, vm.CurrentPassword, vm.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        user.MustChangePassword = false;
        await users.UpdateAsync(user);
        await signIn.RefreshSignInAsync(user);
        await audit.LogAsync("PasswordChanged", "User", user.Id.ToString());
        TempData["Success"] = "Your password has been updated.";
        return RedirectToAction("Index", "Home");
    }

    [AllowAnonymous]
    public IActionResult AccessDenied() => View();
}
