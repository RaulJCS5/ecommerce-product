using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Repository.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EcommerceProduct.API.Repository.Implementation
{
    public class UserRepository : IUserRepository
    {
        private readonly ProductContext _context;

        public UserRepository(ProductContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<User?> GetUserByUsernameAsync(string username)
        {
            return await _context.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == username);
        }

        public async Task<User?> GetUserByEmailAsync(string email)
        {
            return await _context.Users
                .FirstOrDefaultAsync(u => u.Email == email);
        }

        public async Task<User?> GetUserByIdAsync(int id)
        {
            return await _context.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == id);
        }

        public Task<User?> GetUserForUpdateAsync(int id) =>
            _context.Users.FirstOrDefaultAsync(user => user.Id == id);

        public async Task<User?> GetUserWithCustomerAsync(int id)
        {
            return await _context.Users
                .Include(u => u.Customer)
                .FirstOrDefaultAsync(u => u.Id == id);
        }

        public async Task<Customer> CreateCustomerProfileAsync(int userId, Customer customer)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null)
            {
                throw new ArgumentException("User not found", nameof(userId));
            }

            customer.UserId = userId;
            _context.Customers.Add(customer);
            await _context.SaveChangesAsync();

            // Load the customer with user information
            var createdCustomer = await _context.Customers
                .Include(c => c.User)
                .FirstOrDefaultAsync(c => c.Id == customer.Id);

            return createdCustomer ?? customer;
        }

        public async Task<bool> UserHasCustomerProfileAsync(int userId)
        {
            return await _context.Customers
                .AnyAsync(c => c.UserId == userId);
        }

        public async Task<User> CreateUserAsync(User user)
        {
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            return user;
        }

        public async Task<bool> UserExistsAsync(string username, string email)
        {
            return await _context.Users
                .AnyAsync(u => u.Username == username || u.Email == email);
        }

        public async Task UpdateLastLoginAsync(int userId)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user != null)
            {
                user.LastLoginAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }
        }
        public async Task<bool> DeleteUserAsync(int userId)
        {
            var user = await _context.Users
                .Include(u => u.Customer) // Include customer profile if exists
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
            {
                return false; // User not found
            }

            // If the user has a customer profile, remove it first
            if (user.Customer != null)
            {
                _context.Customers.Remove(user.Customer);
            }

            _context.Users.Remove(user);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<IEnumerable<User>> GetAllUsersAsync()
        {
            return await _context.Users
                //.Include(u => u.Customer)
                //.OrderBy(u => u.LastName)
                //.ThenBy(u => u.FirstName)
                .ToListAsync();
        }

        public async Task<int> GetTotalUsersCountAsync()
        {
            return await _context.Users.CountAsync();
        }

        public Task<AdminPage<User>> GetAdminUsersAsync(AdminUserQuery page)
        {
            var users = _context.Users.AsNoTracking();
            if (page.Role is { } role)
                users = users.Where(user => user.Role == role);
            if (page.IsActive is { } active)
                users = users.Where(user => user.IsActive == active);
            if (page.SearchTerm is { } term)
                users = users.Where(user => user.Username.ToLower().Contains(term) || user.Email.ToLower().Contains(term)
                    || user.FirstName.ToLower().Contains(term) || user.LastName.ToLower().Contains(term));

            return users.OrderBy(user => user.Username).ThenBy(user => user.Id).ToAdminPageAsync(page);
        }

        public Task<IDbContextTransaction> BeginTransactionAsync() => _context.Database.BeginTransactionAsync();

        public async Task<bool> IsOnlyActiveAdminAsync(int userId) =>
            !await _context.Users.AnyAsync(user => user.Id != userId && user.IsActive && user.Role == "Admin");

        public Task<bool> HasOrdersAsync(int userId) =>
            _context.Orders.AnyAsync(order => order.Customer!.UserId == userId);

        public async Task<bool> TryReplacePasswordHashAsync(int userId, string expectedHash, string newHash) =>
            await _context.Users.Where(user => user.Id == userId && user.IsActive && user.PasswordHash == expectedHash)
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.PasswordHash, newHash)) == 1;

        public void UpdateUser(User user)
        {
            // Entity Framework will track changes automatically for entities already in context
            // If the entity is not being tracked, attach and mark as modified
            if (_context.Entry(user).State == EntityState.Detached)
            {
                _context.Users.Attach(user);
                _context.Entry(user).State = EntityState.Modified;
            }
        }

        public async Task<bool> SaveChangesAsync()
        {
            return await _context.SaveChangesAsync() >= 0;
        }
    }
}
