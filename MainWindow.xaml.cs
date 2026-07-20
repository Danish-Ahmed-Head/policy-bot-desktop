using System;
using System.Data.SqlClient;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Security.Cryptography;
using System.Text;
using OtpNet;
using ZXing;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using PolicyChatbot;
using System.Linq;
using System.Timers;

namespace bot
{
    public partial class MainWindow : Window
    {
        private readonly string logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "connection_log.txt");
        private Timer _logoTimer;
        private Timer _healthCheckTimer;
        private string currentUsername;
        private string currentRole;
        private string currentPosition;
        private string currentPositionId;
        private string currentExperience;
        private Dictionary<string, int> failedAttempts = new Dictionary<string, int>();
        private DateTime lastAttemptReset = DateTime.MinValue;

        private readonly string connectionString = "Server=DANISH;Database=PolicyManagement;Integrated Security=True;";
        private readonly string firestoreProjectId = "policy-b021b";
        private readonly HttpClient _httpClient = new HttpClient();

        public MainWindow()
        {
            InitializeComponent();
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            LogoPanel.Visibility = Visibility.Visible;
            LoginPanel.Visibility = Visibility.Collapsed;
            TwoFactorPanel.Visibility = Visibility.Collapsed;

            _logoTimer = new Timer(5000);
            _logoTimer.Elapsed += (s, e) => Dispatcher.Invoke(TransitionToLogin);
            _logoTimer.AutoReset = false;
            _logoTimer.Start();
            LogToFile("Logo timer started for 5 seconds.");
        }

        private void TransitionToLogin()
        {
            try
            {
                LogToFile("Transitioning to LoginPanel...");
                LogoPanel.Visibility = Visibility.Collapsed;
                LoginPanel.Visibility = Visibility.Visible;
                _logoTimer.Stop();
                _logoTimer.Dispose();
                LogToFile("Logo timer stopped and disposed.");
            }
            catch (Exception ex)
            {
                LogToFile($"Error during transition to LoginPanel: {ex.Message}");
                LogoPanel.Visibility = Visibility.Collapsed;
                LoginPanel.Visibility = Visibility.Visible;
            }
        }

        private void LogToFile(string message)
        {
            try
            {
                File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}: [MainWindow] {message}\n");
            }
            catch
            {
                // Ignore logging errors
            }
        }

        private string HashPassword(string password, string salt)
        {
            using (var sha256 = SHA256.Create())
            {
                var hashedBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(password + salt));
                return BitConverter.ToString(hashedBytes).Replace("-", "").ToLower();
            }
        }

        private async Task<(bool Success, string Role, string Position, string PositionId, string Experience, string PasswordHash, string Salt, bool IsActive, bool TwoFactorEnabled)> AuthenticateUserAsync(string username, string password)
        {
            try
            {
                using (var connection = new SqlConnection(connectionString))
                {
                    const string query = @"SELECT Role, Position, PositionId, Experience, PasswordHash, Salt, IsActive, TwoFactorEnabled
                                         FROM PolicyManagement.dbo.UsersInfo 
                                         WHERE Username = @Username";
                    using (var command = new SqlCommand(query, connection))
                    {
                        command.Parameters.AddWithValue("@Username", username);
                        await connection.OpenAsync();
                        LogToFile("SQL connection opened successfully.");
                        using (var reader = await command.ExecuteReaderAsync())
                        {
                            if (reader.Read())
                            {
                                bool isActive = reader["IsActive"] != DBNull.Value && (bool)reader["IsActive"];
                                if (!isActive)
                                {
                                    Dispatcher.Invoke(() =>
                                        MessageBox.Show("Your account is disabled. Please contact the admin.", "Account Disabled", MessageBoxButton.OK, MessageBoxImage.Warning)
                                    );
                                    LogToFile($"Login failed for {username}: Account disabled.");
                                    return (false, null, null, null, null, null, null, false, false);
                                }

                                string storedHash = reader["PasswordHash"]?.ToString();
                                string salt = reader["Salt"]?.ToString();
                                string hashedPassword = HashPassword(password, salt);
                                if (hashedPassword != storedHash)
                                {
                                    LogToFile($"Password does not match for {username}.");
                                    return (false, null, null, null, null, null, null, false, false);
                                }

                                string role = reader["Role"]?.ToString() ?? "Employee";
                                string position = reader.IsDBNull(reader.GetOrdinal("Position")) ? null : reader["Position"].ToString();
                                string positionId = reader.IsDBNull(reader.GetOrdinal("PositionId")) ? null : reader["PositionId"].ToString();
                                string experience = reader.IsDBNull(reader.GetOrdinal("Experience")) ? "0-1 years" : reader["Experience"].ToString();
                                bool twoFactorEnabled = reader["TwoFactorEnabled"] != DBNull.Value && (bool)reader["TwoFactorEnabled"];
                                LogToFile($"Password verified for {username}. Role: {role}, 2FA: {twoFactorEnabled}");
                                return (true, role, position, positionId, experience, storedHash, salt, isActive, twoFactorEnabled);
                            }
                            LogToFile($"No user found with username: {username}");
                            return (false, null, null, null, null, null, null, false, false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Database error during login: {ex.Message}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Database error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: AuthenticateUserAsync failed: {ex.Message}\n");
                return (false, null, null, null, null, null, null, false, false);
            }
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            string username = UsernameTextBox.Text.Trim();
            string password = PasswordBox.Password.Trim();

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Please enter both username and password.", "Input Error", MessageBoxButton.OK, MessageBoxImage.Warning)
                );
                return;
            }

            if ((DateTime.Now - lastAttemptReset).TotalMinutes > 30)
            {
                failedAttempts.Clear();
                lastAttemptReset = DateTime.Now;
            }

            if (failedAttempts.ContainsKey(username) && failedAttempts[username] >= 5)
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Account locked due to too many failed attempts. Try again later.", "Account Locked", MessageBoxButton.OK, MessageBoxImage.Warning)
                );
                return;
            }

            var (success, role, position, positionId, experience, _, _, _, twoFactorEnabled) = await AuthenticateUserAsync(username, password);
            if (success)
            {
                currentUsername = username;
                currentRole = role;
                currentPosition = position;
                currentPositionId = positionId;
                currentExperience = experience;
                failedAttempts.Remove(username);
                if (twoFactorEnabled)
                {
                    LogToFile("User requires 2FA. Showing TwoFactorPanel.");
                    Dispatcher.Invoke(() =>
                    {
                        LoginPanel.Visibility = Visibility.Collapsed;
                        TwoFactorPanel.Visibility = Visibility.Visible;
                    });
                }
                else
                {
                    LogToFile($"Login successful for {username}. Opening role-specific window.");
                    await OpenRoleWindow(role, position, positionId, experience, username);
                }
            }
            else
            {
                int currentAttempts;
                failedAttempts.TryGetValue(username, out currentAttempts);
                failedAttempts[username] = currentAttempts + 1;
                int remainingAttempts = 5 - failedAttempts[username];
                string message = "Incorrect username or password.";
                if (remainingAttempts <= 3)
                    message += $" {remainingAttempts} attempts remaining before account is locked.";
                Dispatcher.Invoke(() =>
                    MessageBox.Show(message, "Login Failed", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                LogToFile($"Login failed for {username}. Attempts: {failedAttempts[username]}");
            }
        }

        private async Task OpenRoleWindow(string role, string position, string positionId, string experience, string username)
        {
            try
            {
                using (var connection = new SqlConnection(connectionString))
                {
                    var cmd = new SqlCommand("UPDATE PolicyManagement.dbo.UsersInfo SET LastLogin = GETDATE() WHERE Username = @Username", connection);
                    cmd.Parameters.AddWithValue("@Username", username);
                    await connection.OpenAsync();
                    await cmd.ExecuteNonQueryAsync();
                    LogToFile($"Updated LastLogin for {username}");
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Error logging login time: {ex.Message}");
            }

            Window window = null;
            if (role == "Admin")
            {
                window = new AdminWindow(username, role);
            }
            else if (role == "HR")
            {
                window = new HRWindow(username, role);
            }
            else
            {
                if (string.IsNullOrEmpty(position) || string.IsNullOrEmpty(positionId))
                {
                    Dispatcher.Invoke(() =>
                        MessageBox.Show("Employee must have a valid Position and PositionId.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                    );
                    LogToFile($"Invalid position or positionId for {username}");
                    return;
                }

                string sessionId = Guid.NewGuid().ToString();
                window = new EmployeeWindow(username, position, positionId, experience, sessionId);
            }

            if (window == null)
            {
                LogToFile($"Unknown role: {role}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Invalid user role.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                return;
            }

            try
            {
                window.Show();
                LogToFile($"Opened {role} window for {username}");
                Close();
            }
            catch (Exception ex)
            {
                LogToFile($"Error opening {role} window: {ex.Message}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Failed to open {role} window.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
            }
        }

        private bool VerifyTwoFactorCode(string username, string code)
        {
            try
            {
                string secretKey = GetTwoFactorSecret(username);
                if (string.IsNullOrEmpty(secretKey) || !IsValidBase32(secretKey))
                {
                    LogToFile($"No valid 2FA secret found for {username}");
                    return false;
                }
                var totp = new Totp(Base32Encoding.ToBytes(secretKey));
                bool isValid = totp.VerifyTotp(code, out long timeStepMatched, new VerificationWindow(2, 2));
                LogToFile($"2FA code verification for {username}: {(isValid ? "Valid" : "Invalid")}");
                return isValid;
            }
            catch (Exception ex)
            {
                LogToFile($"Error verifying 2FA code: {ex.Message}");
                return false;
            }
        }

        private bool IsValidBase32(string input)
        {
            const string base32Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            return !string.IsNullOrEmpty(input) && input.All(c => base32Chars.Contains(c));
        }

        private string GenerateSecretKey()
        {
            var key = KeyGeneration.GenerateRandomKey(20);
            return Base32Encoding.ToString(key);
        }

        private string GetTwoFactorSecret(string username)
        {
            try
            {
                using (var connection = new SqlConnection(connectionString))
                {
                    var cmd = new SqlCommand("SELECT TwoFactorSecret FROM PolicyManagement.dbo.UsersInfo WHERE Username = @Username", connection);
                    cmd.Parameters.AddWithValue("@Username", username);
                    connection.Open();
                    string secret = cmd.ExecuteScalar()?.ToString();
                    LogToFile($"Retrieved 2FA secret for {username}: {(string.IsNullOrEmpty(secret) ? "None" : "Found")}");
                    return secret;
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Database error retrieving 2FA secret: {ex.Message}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Database error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                return null;
            }
        }

        private bool SaveTwoFactorSecret(string username, string secretKey)
        {
            try
            {
                using (var connection = new SqlConnection(connectionString))
                {
                    var cmd = new SqlCommand("UPDATE PolicyManagement.dbo.UsersInfo SET TwoFactorEnabled = 1, TwoFactorSecret = @SecretKey WHERE Username = @Username", connection);
                    cmd.Parameters.AddWithValue("@Username", username);
                    cmd.Parameters.AddWithValue("@SecretKey", secretKey);
                    connection.Open();
                    int rowsAffected = cmd.ExecuteNonQuery();
                    LogToFile($"Saved 2FA secret for {username}: {rowsAffected} rows affected");
                    return rowsAffected > 0;
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Database error saving 2FA secret: {ex.Message}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Database error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                return false;
            }
        }

        private string GetUserEmail(string username)
        {
            try
            {
                using (var connection = new SqlConnection(connectionString))
                {
                    var cmd = new SqlCommand("SELECT Email FROM PolicyManagement.dbo.UsersInfo WHERE Username = @Username", connection);
                    cmd.Parameters.AddWithValue("@Username", username);
                    connection.Open();
                    string email = cmd.ExecuteScalar()?.ToString();
                    LogToFile($"Retrieved email for {username}: {email ?? "None"}");
                    return email ?? (username + "@example.com");
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Error retrieving user email: {ex.Message}");
                return username + "@example.com";
            }
        }

        private string GenerateQRCodeUrl(string issuer, string account, string secretKey)
        {
            return $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secretKey}&issuer={Uri.EscapeDataString(issuer)}";
        }

        private void ShowQRCode(string qrCodeUrl)
        {
            try
            {
                var writer = new BarcodeWriter
                {
                    Format = BarcodeFormat.QR_CODE,
                    Options = new ZXing.Common.EncodingOptions
                    {
                        Height = 200,
                        Width = 200
                    }
                };
                var bitmap = writer.Write(qrCodeUrl);
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    stream.Position = 0;
                    var bitmapImage = new BitmapImage();
                    bitmapImage.BeginInit();
                    bitmapImage.StreamSource = stream;
                    bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                    bitmapImage.EndInit();
                    QRCodeImage.Source = bitmapImage;
                    QRCodeImage.Visibility = Visibility.Visible;
                }
                LogToFile("QR code displayed successfully.");
            }
            catch (Exception ex)
            {
                LogToFile($"Error displaying QR code: {ex.Message}");
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Failed to display QR code.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
            }
        }

        private void Verify2FAButton_Click(object sender, RoutedEventArgs e)
        {
            string code = TwoFactorCodeTextBox.Text.Trim();
            if (string.IsNullOrEmpty(code))
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Please enter the 2FA code.", "Input Error", MessageBoxButton.OK, MessageBoxImage.Warning)
                );
                return;
            }

            if (VerifyTwoFactorCode(currentUsername, code))
            {
                Dispatcher.Invoke(() =>
                {
                    OpenRoleWindow(currentRole, currentPosition, currentPositionId, currentExperience, currentUsername);
                });
            }
            else
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Invalid verification code. Please try again.", "Verification Failed", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                LogToFile($"Invalid 2FA code for {currentUsername}");
            }
        }

        private void Setup2FAButton_Click(object sender, RoutedEventArgs e)
        {
            string secretKey = GenerateSecretKey();
            string email = GetUserEmail(currentUsername);
            if (SaveTwoFactorSecret(currentUsername, secretKey))
            {
                string issuer = "Employee Policy Genie";
                string qrCodeUrl = GenerateQRCodeUrl(issuer, email, secretKey);
                ShowQRCode(qrCodeUrl);
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Scan the QR code with Google Authenticator. After scanning, enter the code from the app to verify.", "2FA Setup", MessageBoxButton.OK, MessageBoxImage.Information)
                );
                LogToFile($"2FA setup initiated for {currentUsername}");
            }
            else
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Failed to set up 2FA. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                LogToFile($"Failed to set up 2FA for {currentUsername}");
            }
        }

        private void BackToLoginButton_Click(object sender, RoutedEventArgs e)
        {
            LogToFile("Returning to LoginPanel from TwoFactorPanel.");
            Dispatcher.Invoke(() =>
            {
                TwoFactorPanel.Visibility = Visibility.Collapsed;
                LoginPanel.Visibility = Visibility.Visible;
                QRCodeImage.Visibility = Visibility.Collapsed;
            });
        }

        private void btnMinimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            try
            {
                if (_logoTimer != null)
                {
                    _logoTimer.Stop();
                    _logoTimer.Dispose();
                    LogToFile("Logo timer disposed.");
                }
                if (_healthCheckTimer != null)
                {
                    _healthCheckTimer.Stop();
                    _healthCheckTimer.Dispose();
                    LogToFile("Health check timer disposed.");
                }
                _httpClient?.Dispose();
            }
            catch (Exception ex)
            {
                LogToFile($"Error during cleanup in OnClosed: {ex.Message}");
            }
        }
    }
}