using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ConsanWebApp.Models;

namespace ConsanWebApp.Data
{
    /// <summary>
    /// Admin and Manager accounts, kept in data/accounts.json on the Railway volume
    /// (/app/data) next to the rest of the site's data. Replaces the SQL Server Users table:
    /// the records (Id, email, password hash, role) were copied over unchanged, so existing
    /// logins and login cookies keep working.
    /// </summary>
    public static class AccountStore
    {
        private static readonly object Lock = new object();
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static string _path = "";
        private static List<User> _users = new List<User>();

        public static void Initialize(string dataDir)
        {
            Directory.CreateDirectory(dataDir);
            _path = Path.Combine(dataDir, "accounts.json");

            lock (Lock)
            {
                if (File.Exists(_path))
                {
                    // A file that exists but cannot be read must stop startup rather than
                    // be replaced: overwriting it would lose every account.
                    _users = JsonSerializer.Deserialize<List<User>>(File.ReadAllText(_path), JsonOptions)
                             ?? throw new InvalidOperationException(_path + " is empty or invalid");
                    Console.WriteLine($"✅ Loaded {_users.Count} account(s) from {_path}");
                }
                else
                {
                    _users = new List<User>();
                    SeedDefaultAdmin();
                }
            }
        }

        // Same first-run behaviour the SQL version had: with no accounts at all, create the
        // default admin so a fresh install can log in.
        private static void SeedDefaultAdmin()
        {
            const string adminEmail = "admin@alfurat.com";
            const string adminPassword = "Admin@123456"; // ⚠️ غيّرها فوراً بعد أول تسجيل دخول!
            _users.Add(new User
            {
                Id = 1,
                FullName = "مدير النظام",
                Username = adminEmail,
                Email = adminEmail,
                PasswordHash = Hash(adminPassword),
                Role = "Admin",
                IsVerified = true,
                Status = "Active",
                RegisteredAt = DateTime.UtcNow.ToString("o"),
                LastLoginAt = ""
            });
            Persist();
            Console.WriteLine("========================================");
            Console.WriteLine("✅ Seeded Default Admin Account:");
            Console.WriteLine($"   Email:    {adminEmail}");
            Console.WriteLine($"   Password: {adminPassword}");
            Console.WriteLine("   ⚠️  غيّر كلمة المرور فوراً بعد أول تسجيل دخول!");
            Console.WriteLine("========================================");
        }

        private static void Persist()
        {
            // Write to a temp file, then swap it in, so a crash mid-write never leaves a broken file.
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_users, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }

        private static bool SameEmail(string a, string b) =>
            string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>تسجيل الدخول بالإيميل — يُرجع المستخدم إذا نجح، null إذا فشل</summary>
        public static User LoginByEmail(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return null;

            lock (Lock)
            {
                var user = _users.FirstOrDefault(u => SameEmail(u.Email, email) && u.Status == "Active");
                if (user == null) return null;
                if (user.PasswordHash != Hash(password)) return null;

                user.LastLoginAt = DateTime.UtcNow.ToString("o");
                Persist();
                return user;
            }
        }

        /// <summary>جلب كل الحسابات (Admin + Manager) — للعرض في الجدول</summary>
        public static List<AccountListDto> GetAccountsForList()
        {
            lock (Lock)
            {
                return _users
                    .OrderByDescending(u => u.RegisteredAt, StringComparer.Ordinal)
                    .Select(u => new AccountListDto
                    {
                        Id = u.Id,
                        FullName = u.FullName,
                        Email = u.Email,
                        Role = u.Role,
                        IsVerified = u.IsVerified,
                        CreatedAt = u.RegisteredAt
                    })
                    .ToList();
            }
        }

        /// <summary>إنشاء حساب جديد (من لوحة التحكم)</summary>
        public static (bool ok, string error, User created) CreateAccount(CreateAccountDto dto)
        {
            if (dto == null)
                return (false, "بيانات غير صالحة", null);

            if (string.IsNullOrWhiteSpace(dto.FullName))
                return (false, "الاسم الكامل مطلوب", null);

            if (string.IsNullOrWhiteSpace(dto.Email) || !IsValidEmail(dto.Email))
                return (false, "بريد إلكتروني غير صالح", null);

            if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6)
                return (false, "كلمة المرور يجب أن تكون 6 أحرف على الأقل", null);

            if (dto.Role != "Admin" && dto.Role != "Manager")
                return (false, "الدور يجب أن يكون Admin أو Manager", null);

            lock (Lock)
            {
                // لا يمكن تكرار الإيميل (ولا الـ username، وهو نفس الإيميل)
                if (_users.Any(u => SameEmail(u.Email, dto.Email) || SameEmail(u.Username, dto.Email)))
                    return (false, "هذا البريد الإلكتروني مستخدم مسبقاً", null);

                var user = new User
                {
                    Id = _users.Count == 0 ? 1 : _users.Max(u => u.Id) + 1,
                    FullName = dto.FullName.Trim(),
                    Username = dto.Email.Trim(),
                    Email = dto.Email.Trim(),
                    PasswordHash = Hash(dto.Password),
                    Role = dto.Role,
                    IsVerified = true, // الأدمن ينشئه فيكون موثّقاً مباشرة
                    Status = "Active",
                    RegisteredAt = DateTime.UtcNow.ToString("o"),
                    LastLoginAt = ""
                };

                _users.Add(user);
                Persist();
                return (true, "", user);
            }
        }

        /// <summary>تغيير كلمة مرور حساب (Admin فقط)</summary>
        public static (bool ok, string error) ChangeUserPassword(int userId, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
                return (false, "كلمة المرور يجب أن تكون 6 أحرف على الأقل");

            lock (Lock)
            {
                var user = _users.FirstOrDefault(u => u.Id == userId);
                if (user == null)
                    return (false, "الحساب غير موجود");

                user.PasswordHash = Hash(newPassword);
                Persist();
                return (true, "");
            }
        }

        /// <summary>حذف حساب (Admin فقط — ولا يمكنه حذف نفسه)</summary>
        public static (bool ok, string error) DeleteAccount(int userId, int currentAdminId)
        {
            if (userId == currentAdminId)
                return (false, "لا يمكنك حذف حسابك الخاص");

            lock (Lock)
            {
                var user = _users.FirstOrDefault(u => u.Id == userId);
                if (user == null)
                    return (false, "الحساب غير موجود");

                _users.Remove(user);
                Persist();
                return (true, "");
            }
        }

        /// <summary>التحقق من صحة صيغة الإيميل</summary>
        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            try
            {
                var addr = new System.Net.Mail.MailAddress(email);
                return addr.Address == email.Trim();
            }
            catch
            {
                return false;
            }
        }

        public static string Hash(string input)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input ?? ""));
                var sb = new System.Text.StringBuilder();
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
