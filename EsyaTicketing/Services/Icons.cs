using Microsoft.AspNetCore.Html;

namespace EsyaTicketing.Services;

/// <summary>Small inline SVG icon set (stroke icons unless noted). Usage in Razor: @Icons.Svg("bell")</summary>
public static class Icons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["doc"] = "<path fill='currentColor' stroke='none' d='M6 2h8l5 5v15H6z'/><path fill='#fff' stroke='none' d='M14 2v5h5z' opacity='.55'/>",
        ["user"] = "<circle cx='12' cy='8' r='4'/><path d='M4 21c0-4.4 3.6-7 8-7s8 2.6 8 7'/>",
        ["layers"] = "<path d='M12 3l9 4.5-9 4.5-9-4.5z'/><path d='M3 12l9 4.5 9-4.5'/><path d='M3 16.5L12 21l9-4.5'/>",
        ["check"] = "<path d='M4 12.5l5 5L20 6.5' stroke-width='3'/>",
        ["dots"] = "<circle cx='5' cy='12' r='1.6' fill='currentColor'/><circle cx='12' cy='12' r='1.6' fill='currentColor'/><circle cx='19' cy='12' r='1.6' fill='currentColor'/>",
        ["x"] = "<path d='M5 5l14 14M19 5L5 19' stroke-width='3'/>",
        ["bug"] = "<path d='M9 9h6v7a3 3 0 0 1-6 0z'/><path d='M9.5 7a2.5 2.5 0 0 1 5 0'/><path d='M4 11h5M15 11h5M4 16h5M15 16h5M5.5 6l3 3M18.5 6l-3 3'/>",
        ["alert"] = "<circle cx='12' cy='12' r='9'/><path d='M12 7.5v5.5M12 16.5v.5'/>",
        ["code"] = "<path d='M8 8l-5 4 5 4M16 8l5 4-5 4M14 5l-4 14'/>",
        ["refresh"] = "<path d='M20 11a8 8 0 0 0-14.5-3.5L4 9'/><path d='M4 4v5h5'/><path d='M4 13a8 8 0 0 0 14.5 3.5L20 15'/><path d='M20 20v-5h-5'/>",
        ["bell"] = "<path d='M12 3a6 6 0 0 0-6 6v4l-2 3h16l-2-3V9a6 6 0 0 0-6-6z'/><path d='M10 20a2 2 0 0 0 4 0'/>",
        ["logout"] = "<path d='M10 4H5v16h5'/><path d='M15 8l4 4-4 4'/><path d='M19 12H9'/>",
        ["plus"] = "<path d='M12 5v14M5 12h14' stroke-width='2.5'/>",
        ["search"] = "<circle cx='11' cy='11' r='6'/><path d='M20 20l-4.5-4.5'/>",
        ["download"] = "<path d='M12 4v11M7 11l5 5 5-5M5 20h14'/>",
        ["clock"] = "<circle cx='12' cy='12' r='9'/><path d='M12 7v5l3 2'/>",
        ["grid"] = "<rect x='4' y='4' width='6' height='6'/><rect x='14' y='4' width='6' height='6'/><rect x='4' y='14' width='6' height='6'/><rect x='14' y='14' width='6' height='6'/>",
        ["shield"] = "<path d='M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z'/>",
        ["lock"] = "<rect x='5' y='11' width='14' height='9' rx='1'/><path d='M8 11V8a4 4 0 0 1 8 0v3'/>",
        ["clip"] = "<path d='M20 11l-8.5 8.5a5 5 0 0 1-7-7L13 4a3.5 3.5 0 0 1 5 5l-8.5 8.5a2 2 0 0 1-3-3L14 7'/>",
        ["caret"] = "<path d='M6 9l6 6 6-6' stroke-width='2.5'/>",
        ["menu"] = "<path d='M4 6h16M4 12h16M4 18h16' stroke-width='2.5'/>",
    };

    public static IHtmlContent Svg(string name, string cssClass = "ico")
    {
        var body = Paths.TryGetValue(name, out var p) ? p : Paths["grid"];
        return new HtmlString(
            $"<svg class=\"{cssClass}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" " +
            $"stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">{body}</svg>");
    }

    public static string ForType(Models.TicketType t) => t switch
    {
        Models.TicketType.Bug => "bug",
        Models.TicketType.Issue => "alert",
        Models.TicketType.NewDevelopment => "code",
        Models.TicketType.ChangeRequest => "refresh",
        Models.TicketType.SecurityFinding => "shield",
        Models.TicketType.DataIssue => "layers",
        Models.TicketType.Query => "search",
        _ => "grid"
    };
}
