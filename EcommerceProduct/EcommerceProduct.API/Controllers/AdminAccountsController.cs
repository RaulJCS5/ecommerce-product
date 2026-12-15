using System.Security.Claims;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcommerceProduct.API.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = "MustBeAdmin")]
public sealed class AdminAccountsController(IUserService users, ICustomerService customers,
    IWebHostEnvironment environment, ILogger<AdminAccountsController> logger) : ControllerBase
{
    [HttpGet("users")]
    public async Task<ActionResult<IEnumerable<UserDto>>> GetUsers()
    {
        var accounts = await users.GetAllUsersAsync();
        return Ok(accounts.Select(account => account.ToDto()));
    }

    [HttpGet("users/page")]
    public async Task<ActionResult<AdminPage<UserDto>>> GetUserPage([FromQuery] AdminUserQuery query) =>
        Ok((await users.GetAdminUsersAsync(query)).Map(account => account.ToDto()));

    [HttpGet("users/{id:int}")]
    public async Task<ActionResult<AdminUserDetails>> GetUserDetails(int id)
    {
        var account = await users.GetUserWithCustomerAsync(id);
        if (account == null)
            return NotFound();

        var profile = account.Customer?.ToDto();
        if (profile != null)
            profile.NumberOfOrders = await customers.CountOrdersAsync(profile.Id);

        return Ok(new AdminUserDetails(account.ToDto(), profile));
    }

    [HttpPut("users/{id:int}")]
    public async Task<IActionResult> UpdateUser(int id, AdminAccountUpdate update)
    {
        if (!await users.UpdateAccountAsync(id, update))
            return NotFound();
        LogAccountAction("editou", id);
        return NoContent();
    }

    [HttpPatch("users/{id:int}/role")]
    public async Task<IActionResult> SetRole(int id, UserRoleUpdateDto update)
    {
        if (update.Role is not ("Admin" or "User"))
            return BadRequest("Indica o papel Admin ou User.");
        if (!await users.UpdateRoleAsync(id, update.Role, AdministratorId))
            return NotFound();
        LogAccountAction("alterou o papel de", id);
        return NoContent();
    }

    [HttpPatch("users/{id:int}/status")]
    public async Task<IActionResult> SetStatus(int id, AdminAccountStatus update)
    {
        if (!await users.SetAccountActiveAsync(id, update.IsActive!.Value, AdministratorId))
            return NotFound();
        LogAccountAction(update.IsActive.Value ? "ativou" : "desativou", id);
        return NoContent();
    }

    [HttpPost("users/{id:int}/password/reset")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<AdminPasswordReset>> ResetPassword(int id)
    {
        if (!environment.IsDevelopment())
            return NotFound();

        var password = await users.ResetLocalPasswordAsync(id, AdministratorId);
        if (password == null)
            return NotFound();
        LogAccountAction("redefiniu as credenciais de", id);
        return Ok(new AdminPasswordReset(password));
    }

    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeleteUser(int id)
    {
        if (!await users.DeleteUserAsync(id, AdministratorId))
            return NotFound();
        LogAccountAction("eliminou", id);
        return NoContent();
    }

    [HttpPut("customers/{id:int}")]
    public async Task<IActionResult> UpdateCustomer(int id, CreateCustomerProfileDto profile)
    {
        if (!await customers.UpdateCustomerAsync(id, profile.ToEntity()))
            return NotFound();
        logger.LogInformation("Admin {AdministratorId} updated customer profile {CustomerId}.", AdministratorId, id);
        return NoContent();
    }

    private int AdministratorId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private void LogAccountAction(string action, int userId) =>
        logger.LogInformation("Admin {AdministratorId} {Action} conta {UserId}.", AdministratorId, action, userId);
}
