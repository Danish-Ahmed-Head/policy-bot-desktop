using System;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Threading;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using bot; // Custom namespace for bot-related classes

namespace PolicyChatbot
{
    // Represents the main window for the employee chatbot interface
    public partial class EmployeeWindow : Window
    {
        // Database connection string for SQL Server
        private readonly string connectionString = "Server=DANISH;Database=PolicyManagement;Integrated Security=True;";
        // URLs for initializing and querying the chatbot API
        private readonly string initUrl = "http://localhost:8000/chat";
        private readonly string chatUrl = "http://localhost:8000/ask";
        // Shared HTTP client for making API requests
        private static readonly HttpClient _httpClient;
        // User session details
        private readonly string sessionId;
        private readonly string userName;
        private readonly string userPosition;
        private readonly string userPositionId;
        private readonly string userExperience;
        // Collection to store chat messages for display
        public ObservableCollection<ChatMessage> Messages { get; } = new ObservableCollection<ChatMessage>();
        private UserSession _userSession; // Tracks user session data
        private bool isSidebarOpen = false; // Tracks if sidebar is open
        private Storyboard openSidebarStoryboard; // Animation for opening sidebar
        private Storyboard closeSidebarStoryboard; // Animation for closing sidebar
        private DispatcherTimer _loadingTimer; // Timer for loading animation

        // Static constructor to initialize the HTTP client
        static EmployeeWindow()
        {
            // Configure HTTP client to bypass certificate validation and set max connections
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true,
                MaxConnectionsPerServer = 10
            };

            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(600) // Set timeout to 10 minutes
            };
            // Set JSON as the expected response format
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        // Constructor for the EmployeeWindow
        public EmployeeWindow(string userName, string userPosition, string userPositionId, string userExperience, string initialSessionId)
        {
            try
            {
                InitializeComponent(); // Initialize UI components (defined in XAML)
            }
            catch (Exception ex)
            {
                // Log error to file and show message if UI initialization fails
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: InitializeComponent failed: {ex.Message}\n");
                MessageBox.Show($"Failed to initialize UI: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Close();
                return;
            }

            // Initialize user session and set data context for data binding
            _userSession = new UserSession(userName, userPosition, userPositionId, userExperience);
            DataContext = this;

            // Store user details
            this.userName = userName;
            this.userPosition = userPosition;
            this.userPositionId = userPositionId.PadLeft(2, '0'); // Ensure PositionId is two digits
            this.userExperience = userExperience ?? "0-1 years"; // Default experience if null
            this.sessionId = initialSessionId ?? Guid.NewGuid().ToString(); // Use provided session ID or generate new

            UpdateUserInfo(); // Update UI with user details
            InitializeAnimations(); // Set up sidebar animations
            Loaded += async (s, e) => await InitializeSessionAsync(); // Initialize session when window loads
        }

        // Update UI elements with user information
        private void UpdateUserInfo()
        {
            string designation = $"Role: {userPosition}, ID: {userPositionId}, Exp: {userExperience}";
            UserNameText.Text = userName; // Display username
            UserDesignationText.Text = designation; // Display role, ID, and experience
            SidebarUserName.Text = userName; // Update sidebar username
            SidebarUserDesignation.Text = designation; // Update sidebar designation
            ProfileInitial.Text = userName.Length > 0 ? userName[0].ToString().ToUpper() : "U"; // Show first letter of username
        }

        // Initialize sidebar animations for opening/closing
        private void InitializeAnimations()
        {
            try
            {
                // Load animation storyboards from XAML resources
                openSidebarStoryboard = FindResource("OpenSidebar") as Storyboard;
                closeSidebarStoryboard = FindResource("CloseSidebar") as Storyboard;

                // Set the sidebar as the target for animations
                if (openSidebarStoryboard != null && openSidebarStoryboard.Children.Count > 0)
                    Storyboard.SetTarget(openSidebarStoryboard.Children[0], Sidebar);

                if (closeSidebarStoryboard != null && closeSidebarStoryboard.Children.Count > 0)
                    Storyboard.SetTarget(closeSidebarStoryboard.Children[0], Sidebar);
            }
            catch (Exception ex)
            {
                // Log any errors during animation setup
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: InitializeAnimations failed: {ex.Message}\n");
            }
        }

        // Initialize the chatbot session by sending session ID and position ID to the API
        private async Task InitializeSessionAsync()
        {
            var payload = new
            {
                session_id = sessionId,
                position_id = userPositionId
            };
            var json = JsonSerializer.Serialize(payload); // Convert to JSON

            using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120))) // 2-minute timeout
                {
                    try
                    {
                        // Send initialization request to API
                        var resp = await _httpClient.PostAsync(initUrl, content, cts.Token);
                        resp.EnsureSuccessStatusCode(); // Throw if request fails
                        await Dispatcher.InvokeAsync(() => StartNewChat()); // Start new chat session
                        await InitializePoliciesAsync(); // Load initial policies
                    }
                    catch (Exception ex)
                    {
                        // Show error if session initialization fails
                        await Dispatcher.InvokeAsync(() =>
                            MessageBox.Show($"Failed to initialize session: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error));
                    }
                }
            }
        }

        // Load initial policies for the user's role
        private async Task InitializePoliciesAsync()
        {
            var initQuery = "What are the policies for my role?";
            var loadingId = AddLoadingMessage("Initializing policies..."); // Show loading message
            try
            {
                // Add user's initial query to the chat
                await Dispatcher.InvokeAsync(() => AddMessage(initQuery, isUser: true));
                var (response, relatedQuestions) = await AskPolicyAsync(initQuery); // Get response from API
                await Dispatcher.InvokeAsync(() =>
                {
                    AddMessage(response, isUser: false); // Add bot's response
                    if (relatedQuestions.Any())
                    {
                        // Add related questions if available
                        AddMessage("Related Questions:", isUser: false, isSystem: true);
                        foreach (var question in relatedQuestions)
                        {
                            AddMessage(question, isUser: false);
                        }
                    }
                    SaveChat(initQuery, response); // Save chat to database
                    LoadChatHistory(); // Update chat history
                });
            }
            finally
            {
                // Remove loading message
                await Dispatcher.InvokeAsync(() => RemoveMessage(loadingId));
            }
        }

        // Handle the "Ask" button click to send a user query
        private async void AskButton_Click(object sender, RoutedEventArgs e)
        {
            var userQuery = QueryInputTextBox.Text.Trim(); // Get user's query
            if (string.IsNullOrEmpty(userQuery)) return; // Ignore empty queries

            AskButton.IsEnabled = false; // Disable button during processing
            var loadingId = AddLoadingMessage("Processing your query..."); // Show loading message
            try
            {
                await Dispatcher.InvokeAsync(() => AddMessage(userQuery, isUser: true)); // Add user query to chat
                var (response, relatedQuestions) = await AskPolicyAsync(userQuery); // Get response from API
                await Dispatcher.InvokeAsync(() =>
                {
                    AddMessage(response, isUser: false); // Add bot response
                    if (relatedQuestions.Any())
                    {
                        // Add related questions if available
                        AddMessage("Related Questions:", isUser: false, isSystem: true);
                        foreach (var question in relatedQuestions)
                        {
                            AddMessage(question, isUser: false);
                        }
                    }
                    SaveChat(userQuery, response); // Save chat to database
                    QueryInputTextBox.Clear(); // Clear input box
                    LoadChatHistory(); // Update chat history
                });
            }
            finally
            {
                // Re-enable button and remove loading message
                await Dispatcher.InvokeAsync(() =>
                {
                    RemoveMessage(loadingId);
                    AskButton.IsEnabled = true;
                });
            }
        }

        // Send a query to the chatbot API and get a response
        private async Task<(string Answer, string[] RelatedQuestions)> AskPolicyAsync(string question)
        {
            var payload = new
            {
                session_id = sessionId,
                question
            };
            var json = JsonSerializer.Serialize(payload); // Convert to JSON

            using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120))) // 2-minute timeout
                {
                    try
                    {
                        // Send query to API
                        var resp = await _httpClient.PostAsync(chatUrl, content, cts.Token);
                        resp.EnsureSuccessStatusCode(); // Throw if request fails
                        var body = await resp.Content.ReadAsStringAsync(); // Read response
                        var obj = JsonSerializer.Deserialize<ChatResponse>(body); // Parse JSON response
                        return (obj.answer, obj.related_questions ?? new string[0]); // Return answer and related questions
                    }
                    catch (Exception ex)
                    {
                        return ($"Error: {ex.Message}", new string[0]); // Return error if request fails
                    }
                }
            }
        }

        // Load chat history from the database
        private void LoadChatHistory()
        {
            try
            {
                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    var query = "SELECT UserQuery, BotResponse, QueryDate FROM PromptHistory WHERE SessionID = @SessionID ORDER BY QueryDate DESC";
                    using (var command = new SqlCommand(query, conn))
                    {
                        command.Parameters.AddWithValue("@SessionID", _userSession.SessionId);
                        using (var reader = command.ExecuteReader())
                        {
                            Dispatcher.Invoke(() =>
                            {
                                PreviousChatsListBox.Items.Clear(); // Clear existing history
                                while (reader.Read())
                                {
                                    // Add chat entries to the history list
                                    var userQuery = reader["UserQuery"].ToString();
                                    var queryDate = Convert.ToDateTime(reader["QueryDate"]).ToString("MMM dd HH:mm");
                                    PreviousChatsListBox.Items.Add($"{queryDate}: {userQuery}");
                                }
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Log and show error if history loading fails
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: LoadChatHistory failed: {ex.Message}\n");
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Error loading chat history: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error));
            }
        }

        // Add a message to the chat display
        private void AddMessage(string text, bool isUser, bool isSystem = false)
        {
            Messages.Add(new ChatMessage
            {
                Text = text,
                IsUser = isUser,
                IsSystem = isSystem,
                Alignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left, // Align user messages right, bot messages left
                Background = isSystem ? Brushes.LightGray : isUser ? new SolidColorBrush(Color.FromRgb(230, 242, 255)) : Brushes.White // Set background color
            });
            ScrollToBottom(); // Scroll to the latest message
        }

        // Add a loading message with animated dots
        private string AddLoadingMessage(string initialText)
        {
            var textBlock = new TextBlock
            {
                Text = initialText,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            };

            var border = new Border
            {
                Child = textBlock,
                Style = FindResource("LoadingMessageStyle") as Style,
                Tag = Guid.NewGuid().ToString() // Unique ID for the message
            };

            // Create a timer to animate dots in the loading message
            _loadingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            int dotCount = 0;
            _loadingTimer.Tick += (s, e) =>
            {
                dotCount = (dotCount + 1) % 4; // Cycle through 0-3 dots
                textBlock.Text = initialText + new string('.', dotCount); // Update text with dots
            };

            Messages.Add(new ChatMessage
            {
                Text = initialText,
                IsUser = false,
                IsSystem = true,
                Alignment = HorizontalAlignment.Left,
                Background = Brushes.LightGray
            });
            _loadingTimer.Start(); // Start animation
            ScrollToBottom();
            return border.Tag.ToString(); // Return message ID
        }

        // Remove a loading message from the chat
        private void RemoveMessage(string id)
        {
            for (int i = Messages.Count - 1; i >= 0; i--)
            {
                if (Messages[i].IsSystem && (Messages[i].Text.StartsWith("Processing your query") || Messages[i].Text.StartsWith("Initializing policies")))
                {
                    Messages.RemoveAt(i); // Remove the loading message
                    _loadingTimer?.Stop(); // Stop the animation timer
                    break;
                }
            }
        }

        // Start a new chat session
        private void StartNewChat()
        {
            Messages.Clear(); // Clear current messages
            Messages.Add(new ChatMessage
            {
                Text = "💡 Frequently Asked Questions:",
                IsUser = false,
                Alignment = HorizontalAlignment.Left,
                Background = Brushes.LightGray,
                IsSystem = true
            });
            _userSession = new UserSession(userName, userPosition, userPositionId, userExperience); // Create new session
            LoadChatHistory(); // Load chat history
        }

        // Save a chat (query and response) to the database
        private void SaveChat(string userQuery, string botResponse)
        {
            try
            {
                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(@"
                        INSERT INTO PromptHistory
                        (UserQuery, BotResponse, DateCreated, SessionID, PositionId, ExperienceRange, Username, QueryDate)
                        VALUES
                        (@q, @r, GETDATE(), @sid, @pid, @exp, @usr, GETDATE())", conn))
                    {
                        // Add parameters to prevent SQL injection
                        cmd.Parameters.AddWithValue("@q", userQuery);
                        cmd.Parameters.AddWithValue("@r", botResponse);
                        cmd.Parameters.AddWithValue("@sid", _userSession.SessionId);
                        cmd.Parameters.AddWithValue("@pid", userPositionId);
                        cmd.Parameters.AddWithValue("@exp", userExperience);
                        cmd.Parameters.AddWithValue("@usr", userName);
                        cmd.ExecuteNonQuery(); // Execute the insert
                    }
                }
            }
            catch (Exception ex)
            {
                // Log error if saving fails
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: SaveChat failed: {ex.Message}\n");
            }
        }

        // Delete a selected chat from the database
        private void DeleteSelectedChat(string query)
        {
            if (string.IsNullOrEmpty(query))
            {
                MessageBox.Show("No chat selected to delete.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Extract the query part from the display format (date: query)
                int colonIndex = query.IndexOf(": ");
                if (colonIndex > 0)
                {
                    query = query.Substring(colonIndex + 2);
                }

                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    var cmd = new SqlCommand(
                        "DELETE FROM PromptHistory WHERE SessionID = @sid AND UserQuery = @query",
                        conn);
                    cmd.Parameters.AddWithValue("@sid", _userSession.SessionId);
                    cmd.Parameters.AddWithValue("@query", query);

                    int rowsAffected = cmd.ExecuteNonQuery();
                    if (rowsAffected > 0)
                    {
                        MessageBox.Show("Chat deleted successfully.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                        LoadChatHistory(); // Refresh history
                    }
                    else
                    {
                        MessageBox.Show("No chat found to delete.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                // Log and show error if deletion fails
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: DeleteChat failed: {ex.Message}\n");
                MessageBox.Show($"Error deleting chat: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Handle selection of a previous chat to display it
        private void PreviousChatsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PreviousChatsListBox.SelectedItem != null)
            {
                string selectedQuery = PreviousChatsListBox.SelectedItem.ToString();
                try
                {
                    // Extract query from display format
                    int colonIndex = selectedQuery.IndexOf(": ");
                    if (colonIndex > 0)
                    {
                        selectedQuery = selectedQuery.Substring(colonIndex + 2);
                    }

                    using (var conn = new SqlConnection(connectionString))
                    {
                        conn.Open();
                        var cmd = new SqlCommand(
                            "SELECT TOP 1 UserQuery, BotResponse FROM PromptHistory WHERE SessionID = @sid AND UserQuery = @query ORDER BY QueryDate DESC",
                            conn);
                        cmd.Parameters.AddWithValue("@sid", _userSession.SessionId);
                        cmd.Parameters.AddWithValue("@query", selectedQuery);

                        Messages.Clear(); // Clear current messages
                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                // Display selected query and response
                                AddMessage(reader["UserQuery"].ToString(), isUser: true);
                                AddMessage(reader["BotResponse"].ToString(), isUser: false);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Log and show error if loading chat fails
                    System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: LoadSelectedChat failed: {ex.Message}\n");
                    MessageBox.Show("Failed to load selected chat.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // Handle logout button click
        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            LogoutPopup.IsOpen = false; // Close logout popup
            var mainWindow = new MainWindow(); // Open main login window
            mainWindow.Show();
            Close(); // Close current window
        }

        // Show/hide placeholder text in the query input box
        private void QueryInputTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            PlaceholderTextBlock.Visibility = string.IsNullOrEmpty(QueryInputTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        // Toggle sidebar visibility
        private void MenuButton_Click(object sender, RoutedEventArgs e)
        {
            if (isSidebarOpen)
            {
                closeSidebarStoryboard?.Begin(); // Close sidebar
            }
            else
            {
                openSidebarStoryboard?.Begin(); // Open sidebar
                Panel.SetZIndex(Sidebar, 10); // Bring sidebar to front
            }
            isSidebarOpen = !isSidebarOpen; // Toggle sidebar state
        }

        // Toggle logout popup visibility
        private void ProfileImageButton_Click(object sender, RoutedEventArgs e)
        {
            LogoutPopup.IsOpen = !LogoutPopup.IsOpen; // Show/hide logout popup
        }

        // Allow dragging the window by clicking the header
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove(); // Move window when dragged
            }
        }

        // Scroll the chat to the latest message
        private void ScrollToBottom()
        {
            MessageScrollViewer.ScrollToBottom();
        }

        // Handle new chat button click
        private void NewChatButton_Click(object sender, RoutedEventArgs e)
        {
            StartNewChat(); // Start a new chat session
            LogoutPopup.IsOpen = false; // Close logout popup
        }

        // Handle delete chat button click
        private void DeleteChatButton_Click(object sender, RoutedEventArgs e)
        {
            if (PreviousChatsListBox.SelectedItem == null)
            {
                MessageBox.Show("Please select a chat to delete.", "No Chat Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show("Are you sure you want to delete the selected chat?", "Confirm Delete",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                string selectedQuery = PreviousChatsListBox.SelectedItem.ToString();
                DeleteSelectedChat(selectedQuery); // Delete selected chat
            }
        }
    }

    // Class to store user session details
    public class UserSession
    {
        public string SessionId { get; private set; }
        public string UserName { get; private set; }
        public string UserPosition { get; private set; }
        public string UserPositionId { get; private set; }
        public string UserExperience { get; private set; }

        public UserSession(string userName, string userPosition, string userPositionId, string userExperience)
        {
            SessionId = Guid.NewGuid().ToString(); // Generate new session ID
            UserName = userName;
            UserPosition = userPosition;
            UserPositionId = userPositionId.PadLeft(2, '0'); // Ensure two-digit PositionId
            UserExperience = userExperience ?? "0-1 years"; // Default experience
        }
    }

    // Class to represent a chatbot response from the API
    public class ChatResponse
    {
        public string answer { get; set; } // Bot's answer
        public string[] related_questions { get; set; } // Related questions
    }

    // Class to represent a chat message in the UI
    public class ChatMessage
    {
        public string Text { get; set; } // Message text
        public bool IsUser { get; set; } // True if message is from user
        public bool IsSystem { get; set; } // True if message is system-generated (e.g., loading)
        public HorizontalAlignment Alignment { get; set; } // Message alignment (left/right)
        public Brush Background { get; set; } // Message background color
    }

    // Converter to apply different styles to user and bot messages
    [ValueConversion(typeof(bool), typeof(Style))]
    public class MessageStyleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            bool isUser = (bool)value;
            string styleKey = isUser ? "UserMessageStyle" : "BotMessageStyle"; // Choose style based on message type
            try
            {
                // Try to find style in window or application resources
                if (Application.Current.MainWindow != null)
                {
                    return Application.Current.MainWindow.FindResource(styleKey);
                }
                return Application.Current.FindResource(styleKey);
            }
            catch (ResourceReferenceKeyNotFoundException ex)
            {
                // Log error and return a default style if resource is missing
                System.IO.File.AppendAllText("chat_errors.log", $"{DateTime.Now}: Resource not found: {styleKey}. Error: {ex.Message}\n");
                return new Style(typeof(Border))
                {
                    Setters = {
                        new Setter(Border.BackgroundProperty, isUser ? new SolidColorBrush(Color.FromRgb(230, 242, 255)) : Brushes.White),
                        new Setter(Border.CornerRadiusProperty, new CornerRadius(8)),
                        new Setter(Border.PaddingProperty, new Thickness(12)),
                        new Setter(Border.MarginProperty, new Thickness(5)),
                        new Setter(Border.MaxWidthProperty, 500.0),
                        new Setter(Border.HorizontalAlignmentProperty, isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left)
                    }
                };
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException(); // Not needed for this use case
        }
    }
}