using System.Security.Claims;
using Cems.Services;
using Microsoft.AspNetCore.Mvc;

namespace Cems.Controllers;

public abstract class BaseController : Controller
{
    protected string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    protected void Flash(Outcome outcome)
    {
        TempData["Notice"] = outcome.Message;
        TempData["NoticeStyle"] = outcome.Success ? "success" : "warning";
    }
}
