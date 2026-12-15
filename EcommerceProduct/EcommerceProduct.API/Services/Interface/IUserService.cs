using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;

namespace EcommerceProduct.API.Services.Interface
{
    public interface IUserService
    {
        Task<User?> ValidateUserAsync(string username, string password);
        Task<User> RegisterUserAsync(User user, string password);
        Task<User?> GetUserByUsernameAsync(string username);
        Task<User?> GetUserByIdAsync(int id);
        Task<User?> GetUserWithCustomerAsync(int id);
        Task<User?> GetUserByEmailAsync(string email);
        Task<bool> UserExistsAsync(string username, string email);
        Task UpdateLastLoginAsync(int userId);
        Task<bool> DeleteUserAsync(int userId, int administratorId);
        Task<IEnumerable<User>> GetAllUsersAsync();
        Task<AdminPage<User>> GetAdminUsersAsync(AdminUserQuery query);
        Task<bool> UpdateAccountAsync(int userId, AdminAccountUpdate update);
        Task<bool> UpdateRoleAsync(int userId, string role, int administratorId);
        Task<bool> SetAccountActiveAsync(int userId, bool active, int administratorId);
        Task<string?> ResetLocalPasswordAsync(int userId, int administratorId);
        Task<bool> ChangeLocalPasswordAsync(int userId, ChangeLocalPassword request);
    }
}
