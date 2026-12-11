using Cems.Data;
using Cems.Models;
using Cems.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cems.Controllers;

public class AccountController(CampusDb db, UserManager<CampusUser> users, SignInManager<CampusUser> signIn) : BaseController
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => User.Identity?.IsAuthenticated == true
        ? Next(returnUrl) : View(new LoginInput { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Login(LoginInput input)
    {
        if (User.Identity?.IsAuthenticated == true)
            return Next(input.ReturnUrl);
        if (!ModelState.IsValid)
            return View(input);
        var result = await signIn.PasswordSignInAsync(input.Email.Trim(), input.Password, false, lockoutOnFailure: true);
        if (result.Succeeded)
            return Next(input.ReturnUrl);

        ModelState.AddModelError("", "The email or password is incorrect.");
        return View(input);
    }

    [HttpGet]
    public IActionResult SignUp(string? returnUrl) => User.Identity?.IsAuthenticated == true
        ? Next(returnUrl) : View(new SignUpInput { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> SignUp(SignUpInput input)
    {
        if (User.Identity?.IsAuthenticated == true)
            return Next(input.ReturnUrl);
        if (!ModelState.IsValid)
            return View(input);

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = new CampusUser
        {
            DisplayName = input.DisplayName.Trim(), Email = input.Email.Trim(), UserName = input.Email.Trim()
        };
        var result = await users.CreateAsync(user, input.Password);
        if (result.Succeeded)
            result = await users.AddToRoleAsync(user, Roles.Participant);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError("", error.Code is "DuplicateEmail" or "DuplicateUserName"
                    ? "An account already uses this email." : error.Description);
            return View(input);
        }

        await transaction.CommitAsync();
        Flash(new Outcome("Account created. Sign in to continue.", true));
        return RedirectToAction(nameof(Login), new { returnUrl = Url.IsLocalUrl(input.ReturnUrl) ? input.ReturnUrl : null });
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction("Index", "Events");
    }

    [HttpGet]
    public IActionResult Denied() => StatusCode(403);

    private IActionResult Next(string? returnUrl) => Url.IsLocalUrl(returnUrl)
        ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Events");
}
