using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;
using System.Text;

namespace EcommerceProduct.API.Services.Implementation
{
    public class UserService : IUserService
    {
        private readonly IUserRepository _userRepository;
        private readonly IPasswordHasher<User> _passwordHasher;

        public UserService(IUserRepository userRepository, IPasswordHasher<User> passwordHasher)
        {
            _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
            _passwordHasher = passwordHasher;
        }

        public async Task<User?> ValidateUserAsync(string username, string password)
        {
            var user = await _userRepository.GetUserByUsernameAsync(username);

            if (user == null || !user.IsActive)
                return null;

            var verification = VerifyPassword(user, password);

            if (verification == PasswordVerificationResult.Failed)
                return null;

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                var newHash = _passwordHasher.HashPassword(user, password);
                if (!await _userRepository.TryReplacePasswordHashAsync(user.Id, user.PasswordHash, newHash))
                    return null;
                user.PasswordHash = newHash;
            }

            return user;
        }

        public async Task<User> RegisterUserAsync(User user, string password)
        {
            if (await UserExistsAsync(user.Username, user.Email))
                throw new InvalidOperationException("Username or email already exists");

            user.PasswordHash = _passwordHasher.HashPassword(user, password);
            user.CreatedAt = DateTime.UtcNow;

            return await _userRepository.CreateUserAsync(user);
        }

        public async Task<User?> GetUserByUsernameAsync(string username)
        {
            return await _userRepository.GetUserByUsernameAsync(username);
        }
        public async Task<User?> GetUserByIdAsync(int id)
        {
            return await _userRepository.GetUserByIdAsync(id);
        }

        public async Task<User?> GetUserWithCustomerAsync(int id)
        {
            return await _userRepository.GetUserWithCustomerAsync(id);
        }

        public async Task<User?> GetUserByEmailAsync(string email)
        {
            return await _userRepository.GetUserByEmailAsync(email);
        }

        public async Task<bool> UserExistsAsync(string username, string email)
        {
            return await _userRepository.UserExistsAsync(username, email);
        }

        public async Task UpdateLastLoginAsync(int userId)
        {
            await _userRepository.UpdateLastLoginAsync(userId);
        }
        public async Task<bool> DeleteUserAsync(int userId, int administratorId)
        {
            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserByIdAsync(userId);
            if (user == null)
                return false;

            await ProtectAdministratorAsync(user, administratorId);
            if (await _userRepository.HasOrdersAsync(userId))
                throw new ResourceConflictException("Desativa a conta para preservar o histórico de encomendas.");

            await _userRepository.DeleteUserAsync(userId);
            await transaction.CommitAsync();
            return true;
        }

        public Task<AdminPage<User>> GetAdminUsersAsync(AdminUserQuery query) => _userRepository.GetAdminUsersAsync(query);

        public async Task<bool> UpdateAccountAsync(int userId, AdminAccountUpdate update)
        {
            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserForUpdateAsync(userId);
            if (user == null)
                return false;

            var email = update.Email.Trim();
            var existing = await _userRepository.GetUserByEmailAsync(email);
            if (existing != null && existing.Id != userId)
                throw new ResourceConflictException("Este email já está associado a outra conta.");

            user.Email = email;
            user.FirstName = update.FirstName?.Trim() ?? string.Empty;
            user.LastName = update.LastName?.Trim() ?? string.Empty;
            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> UpdateRoleAsync(int userId, string role, int administratorId)
        {
            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserForUpdateAsync(userId);
            if (user == null)
                return false;
            if (user.Role == role)
                return true;

            await ProtectAdministratorAsync(user, administratorId);
            user.Role = role;
            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> SetAccountActiveAsync(int userId, bool active, int administratorId)
        {
            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserForUpdateAsync(userId);
            if (user == null)
                return false;
            if (user.IsActive == active)
                return true;

            if (!active)
                await ProtectAdministratorAsync(user, administratorId);

            user.IsActive = active;
            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<string?> ResetLocalPasswordAsync(int userId, int administratorId)
        {
            if (userId == administratorId)
                throw new ResourceConflictException("Usa a opção Alterar palavra-passe na tua conta.");

            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserForUpdateAsync(userId);
            if (user == null)
                return null;
            if (!user.IsActive)
                throw new ResourceConflictException("Reativa a conta antes de gerar uma palavra-passe.");

            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
            user.PasswordHash = _passwordHasher.HashPassword(user, password);
            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return password;
        }

        public async Task<bool> ChangeLocalPasswordAsync(int userId, ChangeLocalPassword request)
        {
            await using var transaction = await _userRepository.BeginTransactionAsync();
            var user = await _userRepository.GetUserForUpdateAsync(userId);
            if (user is not { IsActive: true } || VerifyPassword(user, request.CurrentPassword) == PasswordVerificationResult.Failed)
                return false;
            if (request.CurrentPassword == request.NewPassword)
                throw new ResourceConflictException("Escolhe uma palavra-passe diferente da atual.");

            user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        private async Task ProtectAdministratorAsync(User user, int administratorId)
        {
            if (user.Id == administratorId)
                throw new ResourceConflictException("Esta operação não está disponível na tua própria conta.");
            if (user is { IsActive: true, Role: "Admin" } && await _userRepository.IsOnlyActiveAdminAsync(user.Id))
                throw new ResourceConflictException("É necessário manter pelo menos um administrador ativo.");
        }

        private PasswordVerificationResult VerifyPassword(User user, string password) =>
            user.PasswordHash.Contains(':') ? VerifyLegacyPassword(password, user.PasswordHash)
                : _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);

        private static PasswordVerificationResult VerifyLegacyPassword(string password, string storedHash)
        {
            var parts = storedHash.Split(':');
            Span<byte> expectedHash = stackalloc byte[32];
            if (parts.Length != 2 ||
                !Convert.TryFromBase64String(parts[0], expectedHash, out var bytesWritten) ||
                bytesWritten != expectedHash.Length)
            {
                return PasswordVerificationResult.Failed;
            }

            var actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(password + parts[1]));
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash)
                ? PasswordVerificationResult.SuccessRehashNeeded
                : PasswordVerificationResult.Failed;
        }

        public async Task<IEnumerable<User>> GetAllUsersAsync()
        {
            return await _userRepository.GetAllUsersAsync();
        }
    }
}
