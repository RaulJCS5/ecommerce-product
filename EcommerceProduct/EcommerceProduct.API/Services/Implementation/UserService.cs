using EcommerceProduct.API.Entities;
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

            var verification = user.PasswordHash.Contains(':')
                ? VerifyLegacyPassword(password, user.PasswordHash)
                : _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);

            if (verification == PasswordVerificationResult.Failed)
                return null;

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = _passwordHasher.HashPassword(user, password);
                await _userRepository.SaveChangesAsync();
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
        public async Task<bool> DeleteUserAsync(int userId)
        {
            return await _userRepository.DeleteUserAsync(userId);
        }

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
