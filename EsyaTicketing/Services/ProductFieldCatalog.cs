using System.Text.Json;

namespace EsyaTicketing.Services;

public record FieldDef(string Key, string Label, string Type = "text", string[]? Options = null);

/// <summary>Product-specific fields shown on the create form and stored as JSON on the ticket.</summary>
public static class ProductFieldCatalog
{
    private static readonly Dictionary<string, FieldDef[]> ByProduct = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HES"] = new[]
        {
            new FieldDef("dcu_id", "DCU ID / Serial"),
            new FieldDef("meter_serials", "Meter serial no(s)"),
            new FieldDef("meter_make", "Meter make / model"),
            new FieldDef("comm_medium", "Communication medium", "select", new[] { "RF Mesh", "GPRS", "PLC", "NB-IoT", "Other" }),
            new FieldDef("command_type", "Command type", "select", new[] { "On-demand read", "Relay connect/disconnect", "Parameter set", "FOTA", "Other" }),
            new FieldDef("command_id", "Command / Transaction ID"),
            new FieldDef("error_code", "Error code"),
        },
        ["MDMS"] = new[]
        {
            new FieldDef("billing_cycle", "Billing cycle / month"),
            new FieldDef("data_type", "Data type", "select", new[] { "Load Profile", "Billing", "Events", "Instantaneous", "Other" }),
            new FieldDef("vee_rule", "VEE rule involved"),
            new FieldDef("meter_or_consumer", "Meter serial / Consumer no."),
            new FieldDef("report_or_api", "Report name / API endpoint"),
        },
        ["OM"] = new[]
        {
            new FieldDef("asset_id", "Asset ID"),
            new FieldDef("location", "Location / Feeder / DT"),
            new FieldDef("activity_id", "Maintenance activity ID"),
            new FieldDef("app_device", "App version & device"),
        },
        ["WFM"] = new[]
        {
            new FieldDef("work_order_id", "Work order ID"),
            new FieldDef("technician_id", "Technician ID"),
            new FieldDef("work_order_type", "Work order type"),
            new FieldDef("app_version", "App version"),
            new FieldDef("device_os", "Device model & OS"),
            new FieldDef("network", "Network condition", "select", new[] { "Good", "Weak", "Offline", "Unknown" }),
        },
        ["CAPP"] = new[]
        {
            new FieldDef("consumer_no", "Consumer / Account no."),
            new FieldDef("mobile_os", "Mobile OS & version"),
            new FieldDef("device_model", "Device model"),
            new FieldDef("app_version", "App version"),
        },
        ["CWEB"] = new[]
        {
            new FieldDef("consumer_no", "Consumer / Account no."),
            new FieldDef("browser", "Browser & version"),
            new FieldDef("page_url", "URL / page"),
        },
        ["VAPT"] = new[]
        {
            new FieldDef("finding_id", "Finding ID"),
            new FieldDef("affected_asset", "Affected asset / URL / IP"),
            new FieldDef("cvss_score", "CVSS v3.1 score"),
            new FieldDef("cvss_vector", "CVSS vector"),
            new FieldDef("cwe", "CWE / OWASP category"),
            new FieldDef("retest_status", "Retest status", "select", new[] { "Open", "Fixed – pending retest", "Retest passed", "Retest failed", "Accepted risk" }),
            new FieldDef("due_date", "Remediation due date", "date"),
            new FieldDef("auditor", "Auditor name"),
        },
    };

    public static IReadOnlyDictionary<string, FieldDef[]> All => ByProduct;

    public static FieldDef[] For(string productCode) =>
        ByProduct.TryGetValue(productCode, out var f) ? f : Array.Empty<FieldDef>();

    /// <summary>Picks only the fields defined for the product from the posted form (x_{key}) and validates them.</summary>
    public static Dictionary<string, string> Collect(string productCode, IFormCollection form)
    {
        var result = new Dictionary<string, string>();
        foreach (var f in For(productCode))
        {
            var raw = form["x_" + f.Key].ToString().Trim();
            if (raw.Length == 0) continue;
            if (raw.Length > 500) raw = raw[..500];
            if (f.Type == "select" && f.Options is not null && !f.Options.Contains(raw)) continue;
            result[f.Key] = raw;
        }
        return result;
    }

    public static string? ToJson(Dictionary<string, string> d) => d.Count == 0 ? null : JsonSerializer.Serialize(d);

    public static List<(string Label, string Value)> Describe(string productCode, string? json)
    {
        var list = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        Dictionary<string, string>? data;
        try { data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); } catch { return list; }
        if (data is null) return list;
        foreach (var f in For(productCode))
            if (data.TryGetValue(f.Key, out var v)) list.Add((f.Label, v));
        return list;
    }
}
