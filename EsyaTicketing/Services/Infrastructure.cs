using EsyaTicketing.Data;
using EsyaTicketing.Models;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Services;

// ---------------------------------------------------------------- audit
public class AuditService(AppDbContext db, ICurrentUser me)
{
    /// <summary>Adds an audit row to the current unit of work; the caller saves.</summary>
    public void Add(string action, string entity, string? entityId = null, string? detail = null, string? actor = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = me.UserId,
            UserName = actor ?? (me.IsAuthenticated ? me.Name : null),
            Action = action,
            Entity = entity,
            EntityId = entityId,
            Detail = detail is { Length: > 1000 } ? detail[..1000] : detail,
            IpAddress = me.Ip,
            CreatedAt = DateTime.UtcNow
        });
    }

    public async Task LogAsync(string action, string entity, string? entityId = null, string? detail = null, string? actor = null)
    {
        Add(action, entity, entityId, detail, actor);
        await db.SaveChangesAsync();
    }
}

// ---------------------------------------------------------------- notifications
public interface INotifier
{
    Task NotifyAsync(IEnumerable<string> recipients, string subject, string body);
}

/// <summary>Placeholder channel: writes notifications to the log. Swap for SMTP / SES / Teams webhooks.</summary>
public class LogNotifier(ILogger<LogNotifier> log) : INotifier
{
    public Task NotifyAsync(IEnumerable<string> recipients, string subject, string body)
    {
        var to = string.Join(", ", recipients.Distinct(StringComparer.OrdinalIgnoreCase));
        if (to.Length > 0) log.LogInformation("[NOTIFY] To: {To} | {Subject} | {Body}", to, subject, body);
        return Task.CompletedTask;
    }
}

// ---------------------------------------------------------------- uploads
public record StoredFile(string StoredName, string FileName, long Size);

public interface IFileScanner
{
    /// <summary>Hook for an antivirus engine (e.g. ClamAV). Return false to reject the file.</summary>
    Task<bool> IsCleanAsync(Stream content);
}

public class NoOpFileScanner : IFileScanner
{
    public Task<bool> IsCleanAsync(Stream content) => Task.FromResult(true);
}

public interface IFileStore
{
    Task<List<string>> ValidateAsync(IReadOnlyList<IFormFile> files);
    Task<StoredFile> SaveAsync(IFormFile file, int ticketId);
    FileStream? Open(string storedName);
}

public class FileStore : IFileStore
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".pdf", ".txt", ".log", ".csv", ".json", ".xml",
        ".xls", ".xlsx", ".doc", ".docx", ".pptx", ".zip", ".mp4"
    };

    private readonly string _root;
    private readonly long _maxBytes;
    private readonly int _maxFiles;
    private readonly IFileScanner _scanner;

    public FileStore(IConfiguration cfg, IWebHostEnvironment env, IFileScanner scanner)
    {
        _root = Path.GetFullPath(cfg["Uploads:Root"] ?? Path.Combine(env.ContentRootPath, "App_Data", "uploads"));
        _maxBytes = (cfg.GetValue<int?>("Uploads:MaxFileMb") ?? 25) * 1024L * 1024L;
        _maxFiles = cfg.GetValue<int?>("Uploads:MaxFiles") ?? 10;
        _scanner = scanner;
        Directory.CreateDirectory(_root);
    }

    public async Task<List<string>> ValidateAsync(IReadOnlyList<IFormFile> files)
    {
        var errors = new List<string>();
        if (files.Count > _maxFiles) errors.Add($"You can attach at most {_maxFiles} files at a time.");
        foreach (var f in files)
        {
            var name = Path.GetFileName(f.FileName);
            var ext = Path.GetExtension(name);
            if (f.Length == 0) { errors.Add($"'{name}' is empty."); continue; }
            if (f.Length > _maxBytes) { errors.Add($"'{name}' is larger than {_maxBytes / 1024 / 1024} MB."); continue; }
            if (!Allowed.Contains(ext)) { errors.Add($"'{name}': file type {ext} is not allowed."); continue; }

            var head = new byte[16];
            int n;
            await using (var s = f.OpenReadStream()) n = await s.ReadAsync(head.AsMemory(0, head.Length));
            if (!SignatureOk(ext.ToLowerInvariant(), head, n, f))
                errors.Add($"'{name}' does not look like a valid {ext} file.");
        }
        return errors;
    }

    public async Task<StoredFile> SaveAsync(IFormFile file, int ticketId)
    {
        await using (var scan = file.OpenReadStream())
        {
            if (!await _scanner.IsCleanAsync(scan))
                throw new InvalidOperationException($"'{file.FileName}' was rejected by the malware scan.");
        }

        var stored = $"{ticketId}/{Guid.NewGuid():N}";
        var path = Path.Combine(_root, stored);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var fs = File.Create(path)) await file.CopyToAsync(fs);

        var clean = SanitizeName(Path.GetFileName(file.FileName));
        return new StoredFile(stored, clean, file.Length);
    }

    public FileStream? Open(string storedName)
    {
        var path = Path.GetFullPath(Path.Combine(_root, storedName));
        // Guard against path traversal even though stored names are server-generated.
        if (!path.StartsWith(_root, StringComparison.Ordinal) || !File.Exists(path)) return null;
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static string SanitizeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Replace("..", "_");
        return name.Length > 150 ? name[^150..] : name;
    }

    private static bool Starts(byte[] h, int n, params byte[] sig) =>
        n >= sig.Length && sig.Select((b, i) => h[i] == b).All(x => x);

    private static bool SignatureOk(string ext, byte[] h, int n, IFormFile f) => ext switch
    {
        ".png" => Starts(h, n, 0x89, 0x50, 0x4E, 0x47),
        ".jpg" or ".jpeg" => Starts(h, n, 0xFF, 0xD8, 0xFF),
        ".gif" => Starts(h, n, 0x47, 0x49, 0x46, 0x38),
        ".pdf" => Starts(h, n, 0x25, 0x50, 0x44, 0x46),
        ".zip" or ".docx" or ".xlsx" or ".pptx" => Starts(h, n, 0x50, 0x4B, 0x03, 0x04) || Starts(h, n, 0x50, 0x4B, 0x05, 0x06),
        ".xls" or ".doc" => Starts(h, n, 0xD0, 0xCF, 0x11, 0xE0),
        ".mp4" => n >= 8 && h[4] == 0x66 && h[5] == 0x74 && h[6] == 0x79 && h[7] == 0x70,
        _ => !h.Take(n).Contains((byte)0) // text-like formats: no NUL bytes
    };
}

// ---------------------------------------------------------------- background job
/// <summary>Closes tickets that have sat in Resolved longer than the configured window with no client reaction.</summary>
public class AutoCloseService(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<AutoCloseService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RunOnce(ct); }
            catch (Exception ex) { log.LogError(ex, "Auto-close job failed"); }
            await Task.Delay(TimeSpan.FromMinutes(15), ct);
        }
    }

    private async Task RunOnce(CancellationToken ct)
    {
        var days = cfg.GetValue<int?>("Tickets:AutoCloseDays") ?? 5;
        var cutoff = DateTime.UtcNow.AddDays(-days);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();   // system context: unfiltered

        var due = await db.Tickets.Where(t => t.Status == TicketStatus.Resolved && t.ResolvedAt != null && t.ResolvedAt < cutoff).ToListAsync(ct);
        foreach (var t in due)
        {
            t.Status = TicketStatus.Closed;
            t.ClosedAt = DateTime.UtcNow;
            t.UpdatedAt = DateTime.UtcNow;
            db.Events.Add(new TicketEvent
            {
                TicketId = t.Id, EventType = "AutoClosed", CreatedAt = DateTime.UtcNow,
                Detail = $"Automatically closed after {days} days in Resolved with no response."
            });
        }
        if (due.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Auto-closed {Count} ticket(s)", due.Count);
        }
    }
}
