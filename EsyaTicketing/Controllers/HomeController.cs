using System.Diagnostics;
using EsyaTicketing.Services;
using EsyaTicketing.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EsyaTicketing.Controllers;

public class HomeController(DashboardService dashboard) : Controller
{
    public async Task<IActionResult> Index([FromQuery] DashboardFilter filter)
        => View(await dashboard.BuildAsync(filter));

    [AllowAnonymous]
    public IActionResult StatusPage(int code)
    {
        ViewBag.Code = code;
        ViewBag.Message = code switch
        {
            404 => "We couldn't find that page or ticket.",
            403 => "You don't have permission to view this.",
            _ => "Something went wrong."
        };
        return View("Error");
    }

    [AllowAnonymous, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        ViewBag.Code = 500;
        ViewBag.Message = "Something went wrong on our side. Please try again.";
        ViewBag.RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
        return View();
    }
}
