using Microsoft.Win32;
using Newtonsoft.Json;
using OtpNet;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ZXing;
using Excel = Microsoft.Office.Interop.Excel;

namespace bot
{
    // Represents the HR dashboard window for managing employee data
    public partial class HRWindow : Window
    {
        private readonly string connectionString = "Server=DANISH;Database=PolicyManagement;Integrated Security=True;"; // SQL Server connection string
        private List<TemplateColumn> templateColumns = new List<TemplateColumn>(); // List of custom columns for Excel template
        private DataTable currentData = new DataTable(); // Holds data from uploaded Excel/CSV files
        private string profileImagePath = null; // Path to uploaded profile image
        private readonly string _username; // HR user's username
        private readonly string _role; // HR user's role
        private int? Id = null; // Stores the ID of the newly registered employee

        // Mapping of position and experience to PositionId
        private readonly Dictionary<(string Position, string Experience), int> positionIdMapping = new Dictionary<(string, string), int>
        {
            { ("ResearchAssistant", "0-1 year"), 1 }, { ("ResearchAssistant", "1-2 years"), 2 },
            { ("Associate", "0-1 year"), 3 }, { ("Associate", "1-2 years"), 4 },
            { ("Analyst", "0-1 year"), 5 }, { ("Analyst", "1-2 years"), 6 },
            { ("AssistantManager", "0-1 year"), 7 }, { ("AssistantManager", "1-2 years"), 8 },
            { ("DeputyManager", "0-1 year"), 9 }, { ("DeputyManager", "1-2 years"), 10 },
            { ("SeniorManager", "0-1 year"), 11 }, { ("SeniorManager", "1-2 years"), 12 },
            { ("GeneralManager", "0-1 year"), 13 }, { ("GeneralManager", "1-2 years"), 14 },
            { ("Director", "0-1 year"), 15 }, { ("Director", "1-2 years"), 16 },
            { ("VicePresident", "0-1 year"), 17 }, { ("VicePresident", "1-2 years"), 18 },
            { ("President", "0-1 year"), 19 }, { ("President", "1-2 years"), 20 }
        };

        // Constructor with username and role
        public HRWindow(string username, string role)
        {
            InitializeComponent(); // Initialize UI components (defined in XAML)
            _username = username;
            _role = role;
            LoadEmployeeData(); // Load employee data into grid
            InitializeRegistrationForm(); // Set up registration form
            Title = $"HR Dashboard - {_username} ({_role})"; // Set window title
        }

        // Default constructor for testing
        public HRWindow()
        {
            InitializeComponent();
            _username = "Unknown";
            _role = "HR";
            LoadEmployeeData();
            InitializeRegistrationForm();
        }

        // Set up the employee registration form
        private void InitializeRegistrationForm()
        {
            // Populate role combobox
            cmbRole.ItemsSource = new List<string> { "HR", "Admin", "Employee" };
            cmbRole.SelectedIndex = 0;

            // Populate position combobox
            cmbPosition.ItemsSource = new List<string>
            {
                "ResearchAssistant", "Associate", "Analyst", "AssistantManager", "DeputyManager",
                "SeniorManager", "GeneralManager", "Director", "VicePresident", "President"
            };
            cmbPosition.SelectedIndex = 0;

            // Populate experience combobox
            cmbExperience.ItemsSource = new List<string> { "0-1 year", "1-2 years" };
            cmbExperience.SelectedIndex = 0;

            // Attach event handlers for 2FA buttons
            btnSetup2FA.Click += BtnSetup2FA_Click;
            btnVerify2FA.Click += BtnVerify2FA_Click;
            QRCodeImage.Visibility = Visibility.Collapsed; // Hide QR code initially
            TwoFAPanel.Visibility = Visibility.Collapsed; // Hide 2FA panel initially
        }

        // Load employee data from database
        private void LoadEmployeeData(string searchText = "")
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    // Query to fetch employee details
                    string query = @"
SELECT Id, FirstName, LastName, Username, Role, Position, PositionId, Experience, Email, PhoneNumber, 
       Presents, Absents, SickLeaves, CasualLeaves, Vacations
FROM PolicyManagement.dbo.UsersInfo;";

                    if (!string.IsNullOrEmpty(searchText))
                    {
                        query += " WHERE FirstName LIKE @SearchText OR LastName LIKE @SearchText OR Role LIKE @SearchText OR Position LIKE @SearchText";
                    }

                    using (SqlCommand command = new SqlCommand(query, connection))
                    {
                        if (!string.IsNullOrEmpty(searchText))
                            command.Parameters.AddWithValue("@SearchText", $"%{searchText}%");

                        SqlDataAdapter adapter = new SqlDataAdapter(command);
                        DataTable dataTable = new DataTable();
                        adapter.Fill(dataTable);

                        EmployeeDataGrid.ItemsSource = dataTable.DefaultView; // Display data in DataGrid
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading employee data: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Load attendance data for a specific employee and display as a pie chart
        private void LoadAttendanceData(int id)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    string query = "SELECT Presents, Absents, SickLeaves, CasualLeaves, Vacations FROM PolicyManagement.dbo.UsersInfo WHERE Id = @Id";

                    using (SqlCommand command = new SqlCommand(query, connection))
                    {
                        command.Parameters.AddWithValue("@Id", id);
                        SqlDataAdapter adapter = new SqlDataAdapter(command);
                        DataTable dataTable = new DataTable();
                        adapter.Fill(dataTable);

                        var plotModel = new PlotModel { Title = "Attendance Distribution" }; // Create pie chart model

                        var pieSeries = new PieSeries
                        {
                            InsideLabelPosition = 0.7,
                            AngleSpan = 360,
                            StartAngle = 0,
                            TextColor = OxyColor.FromRgb(255, 255, 255),
                            FontSize = 12
                        };

                        if (dataTable.Rows.Count > 0)
                        {
                            var row = dataTable.Rows[0];
                            // Add slices for each attendance category
                            pieSeries.Slices.Add(new PieSlice("Presents", Convert.ToDouble(row["Presents"])) { Fill = OxyColor.FromRgb(76, 175, 80) });
                            pieSeries.Slices.Add(new PieSlice("Absents", Convert.ToDouble(row["Absents"])) { Fill = OxyColor.FromRgb(244, 67, 54) });
                            pieSeries.Slices.Add(new PieSlice("Sick Leaves", Convert.ToDouble(row["SickLeaves"])) { Fill = OxyColor.FromRgb(255, 235, 59) });
                            pieSeries.Slices.Add(new PieSlice("Casual Leaves", Convert.ToDouble(row["CasualLeaves"])) { Fill = OxyColor.FromRgb(33, 150, 243) });
                            pieSeries.Slices.Add(new PieSlice("Vacations", Convert.ToDouble(row["Vacations"])) { Fill = OxyColor.FromRgb(156, 39, 176) });
                        }

                        // Add legend to the chart
                        plotModel.Legends.Add(new Legend
                        {
                            LegendPosition = LegendPosition.TopRight,
                            LegendOrientation = LegendOrientation.Vertical
                        });

                        plotModel.Series.Add(pieSeries);
                        AttendanceGraph.Model = plotModel; // Display chart
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading attendance data: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Add a new column to the Excel template
        private void BtnAddColumn_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(txtColumnName.Text))
            {
                templateColumns.Add(new TemplateColumn
                {
                    Name = txtColumnName.Text,
                    SampleValue = chkSampleValue.IsChecked == true ? txtSampleValue.Text : ""
                });

                txtColumnName.Clear();
                txtSampleValue.Clear();
                UpdateColumnsGrid(); // Refresh column grid
            }
            else
            {
                MessageBox.Show("Please enter a column name", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // Update the column grid with current template columns
        private void UpdateColumnsGrid()
        {
            dgColumns.ItemsSource = templateColumns.Select((c, i) => new
            {
                Index = i + 1,
                c.Name,
                c.SampleValue
            }).ToList();
        }

        // Clear all template columns
        private void BtnClearColumns_Click(object sender, RoutedEventArgs e)
        {
            templateColumns.Clear();
            UpdateColumnsGrid();
        }

        // Generate an Excel template based on defined columns
        private void BtnGenerateTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (templateColumns.Count == 0)
            {
                MessageBox.Show("Please add at least one column", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveFileDialog saveDialog = new SaveFileDialog
            {
                Filter = "Excel Files|*.xlsx",
                Title = "Save Excel Template",
                FileName = "custom_template.xlsx"
            };

            if (saveDialog.ShowDialog() == true)
            {
                Excel.Application excelApp = null;
                Excel.Workbook workbook = null;
                Excel.Worksheet worksheet = null;
                Excel.Worksheet instructionsSheet = null;
                try
                {
                    excelApp = new Excel.Application();
                    workbook = excelApp.Workbooks.Add();
                    worksheet = (Excel.Worksheet)workbook.Worksheets[1];
                    worksheet.Name = "Data";

                    // Add column headers and sample values
                    for (int i = 0; i < templateColumns.Count; i++)
                    {
                        worksheet.Cells[1, i + 1] = templateColumns[i].Name;
                        Excel.Range headerCell = (Excel.Range)worksheet.Cells[1, i + 1];
                        headerCell.Font.Bold = true;
                        headerCell.Interior.Color = Excel.XlRgbColor.rgbNavy;
                        headerCell.Font.Color = Excel.XlRgbColor.rgbWhite;
                        headerCell.Borders.LineStyle = Excel.XlLineStyle.xlContinuous;

                        if (!string.IsNullOrEmpty(templateColumns[i].SampleValue))
                        {
                            worksheet.Cells[2, i + 1] = templateColumns[i].SampleValue;
                        }
                    }

                    // Add instructions sheet
                    instructionsSheet = (Excel.Worksheet)workbook.Worksheets.Add();
                    instructionsSheet.Name = "Instructions";
                    instructionsSheet.Cells[1, 1] = "Template Instructions";
                    instructionsSheet.Cells[2, 1] = "1. Fill data in the 'Data' sheet below the headers";
                    instructionsSheet.Cells[3, 1] = "2. Do not modify or delete the header row";
                    instructionsSheet.Cells[4, 1] = "3. Save the file when finished";
                    instructionsSheet.Cells[5, 1] = "4. Upload back to this tool for conversion to JSON";
                    instructionsSheet.Cells[7, 1] = "Template Info:";
                    instructionsSheet.Cells[8, 1] = $"Generated on: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
                    instructionsSheet.Cells[9, 1] = $"Total columns: {templateColumns.Count}";

                    workbook.SaveAs(saveDialog.FileName);
                    MessageBox.Show("Template created successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error creating template: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    // Clean up Excel COM objects
                    if (workbook != null)
                    {
                        workbook.Close();
                        Marshal.ReleaseComObject(workbook);
                    }
                    if (worksheet != null) Marshal.ReleaseComObject(worksheet);
                    if (instructionsSheet != null) Marshal.ReleaseComObject(instructionsSheet);
                    if (excelApp != null)
                    {
                        excelApp.Quit();
                        Marshal.ReleaseComObject(excelApp);
                    }
                }
            }
        }

        // Handle file upload (Excel or CSV)
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openDialog = new OpenFileDialog
            {
                Filter = "Excel/CSV Files|*.xlsx;*.xls;*.csv",
                Title = "Select Excel or CSV File"
            };

            if (openDialog.ShowDialog() == true)
            {
                Excel.Application excelApp = null;
                Excel.Workbook workbook = null;
                Excel.Worksheet worksheet = null;
                try
                {
                    DataTable dt = new DataTable();
                    string filePath = openDialog.FileName;
                    string extension = Path.GetExtension(filePath).ToLower();

                    lblFileName.Content = Path.GetFileName(filePath);

                    if (extension == ".csv")
                    {
                        // Read CSV file
                        using (StreamReader sr = new StreamReader(filePath))
                        {
                            string[] headers = sr.ReadLine().Split(',');
                            foreach (string header in headers)
                            {
                                dt.Columns.Add(header.Trim());
                            }

                            while (!sr.EndOfStream)
                            {
                                string[] rows = sr.ReadLine().Split(',');
                                DataRow dr = dt.NewRow();
                                for (int i = 0; i < headers.Length; i++)
                                {
                                    dr[i] = rows[i].Trim();
                                }
                                dt.Rows.Add(dr);
                            }
                        }
                    }
                    else
                    {
                        // Read Excel file
                        excelApp = new Excel.Application();
                        workbook = excelApp.Workbooks.Open(filePath);
                        worksheet = (Excel.Worksheet)workbook.Worksheets[1];
                        Excel.Range range = worksheet.UsedRange;

                        for (int i = 1; i <= range.Columns.Count; i++)
                        {
                            dt.Columns.Add(((Excel.Range)range.Cells[1, i]).Value2?.ToString() ?? $"Column{i}");
                        }

                        for (int i = 2; i <= range.Rows.Count; i++)
                        {
                            DataRow dr = dt.NewRow();
                            for (int j = 1; j <= range.Columns.Count; j++)
                            {
                                dr[j - 1] = ((Excel.Range)range.Cells[i, j]).Value2?.ToString();
                            }
                            dt.Rows.Add(dr);
                        }
                    }

                    currentData = dt;
                    UpdateConvertTabUI(dt); // Update UI with loaded data
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error reading file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    // Clean up Excel COM objects
                    if (workbook != null)
                    {
                        workbook.Close();
                        Marshal.ReleaseComObject(workbook);
                    }
                    if (worksheet != null) Marshal.ReleaseComObject(worksheet);
                    if (excelApp != null)
                    {
                        excelApp.Quit();
                        Marshal.ReleaseComObject(excelApp);
                    }
                }
            }
        }

        // Update the conversion tab UI with loaded data
        private void UpdateConvertTabUI(DataTable dt)
        {
            dgData.ItemsSource = dt.DefaultView; // Display data in DataGrid

            // Convert data to JSON
            List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
            foreach (DataRow row in dt.Rows)
            {
                var dict = new Dictionary<string, object>();
                foreach (DataColumn col in dt.Columns)
                {
                    dict[col.ColumnName] = row[col];
                }
                rows.Add(dict);
            }
            txtJson.Text = JsonConvert.SerializeObject(rows, Formatting.Indented); // Display JSON

            // Update file details
            txtDetails.Text = $"File: {lblFileName.Content}\n" +
                              $"Rows: {dt.Rows.Count}\n" +
                              $"Columns: {dt.Columns.Count}\n" +
                              $"Columns: {string.Join(", ", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName))}";
        }

        // Download data as CSV
        private void BtnDownloadCsv_Click(object sender, RoutedEventArgs e)
        {
            DownloadFile("csv");
        }

        // Download data as JSON
        private void BtnDownloadJson_Click(object sender, RoutedEventArgs e)
        {
            DownloadFile("json");
        }

        // Save data as CSV or JSON file
        private void DownloadFile(string format)
        {
            if (currentData == null || currentData.Rows.Count == 0)
            {
                MessageBox.Show("No data to download", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveFileDialog saveDialog = new SaveFileDialog
            {
                Filter = format == "csv" ? "CSV Files|*.csv" : "JSON Files|*.json",
                Title = $"Save As {format.ToUpper()}",
                FileName = $"converted_data.{format}"
            };

            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    if (format == "csv")
                    {
                        using (StreamWriter sw = new StreamWriter(saveDialog.FileName))
                        {
                            sw.WriteLine(string.Join(",", currentData.Columns.Cast<DataColumn>().Select(c => c.ColumnName)));
                            foreach (DataRow row in currentData.Rows)
                            {
                                sw.WriteLine(string.Join(",", row.ItemArray.Select(field => $"\"{field?.ToString()?.Replace("\"", "\"\"") ?? ""}\"")));
                            }
                        }
                    }
                    else
                    {
                        List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
                        foreach (DataRow row in currentData.Rows)
                        {
                            var dict = new Dictionary<string, object>();
                            foreach (DataColumn col in currentData.Columns)
                            {
                                dict[col.ColumnName] = row[col];
                            }
                            rows.Add(dict);
                        }

                        File.WriteAllText(saveDialog.FileName, JsonConvert.SerializeObject(rows, Formatting.Indented));
                    }

                    MessageBox.Show("File saved successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error saving file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // Handle search text changes
        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string searchText = SearchTextBox.Text;
            LoadEmployeeData(searchText);
        }

        // Handle search button click
        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            string searchText = SearchTextBox.Text;
            LoadEmployeeData(searchText);
        }

        // Handle employee selection in DataGrid
        private void EmployeeDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EmployeeDataGrid.SelectedItem is DataRowView selectedRow)
            {
                int id = Convert.ToInt32(selectedRow["Id"]);
                LoadAttendanceData(id); // Load attendance chart for selected employee
            }
        }

        // Handle logout button click
        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            MainWindow mainWindow = new MainWindow();
            mainWindow.Show();
            this.Close(); // Close HR window
        }

        // Handle profile image upload
        private void BtnUploadImage_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openDialog = new OpenFileDialog
            {
                Filter = "Image Files|*.jpg;*.jpeg;*.png",
                Title = "Select Profile Image"
            };

            if (openDialog.ShowDialog() == true)
            {
                try
                {
                    string sourcePath = openDialog.FileName;
                    string fileName = Guid.NewGuid().ToString() + Path.GetExtension(sourcePath);
                    string targetFolder = @"C:\PolicyManagement\ProfileImages\";
                    string targetPath = Path.Combine(targetFolder, fileName);

                    Directory.CreateDirectory(targetFolder);
                    File.Copy(sourcePath, targetPath, true);

                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(targetPath);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    imgProfilePreview.Source = bitmap;
                    imgProfilePreview.Visibility = Visibility.Visible;

                    profileImagePath = targetPath; // Store image path
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error uploading image: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    profileImagePath = null;
                    imgProfilePreview.Source = null;
                    imgProfilePreview.Visibility = Visibility.Visible;
                }
            }
        }

        // Minimize the window
        private void btnMinimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        // Toggle between maximized and normal window state
        private void btnMaximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        // Close the window
        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // Register a new employee
        private void BtnRegisterEmployee_Click(object sender, RoutedEventArgs e)
        {
            // Validate required fields
            if (string.IsNullOrEmpty(txtFirstName.Text) || string.IsNullOrEmpty(txtLastName.Text) ||
                string.IsNullOrEmpty(txtEmail.Text) || string.IsNullOrEmpty(txtPhone.Text) ||
                string.IsNullOrEmpty(txtUsername.Text) || string.IsNullOrEmpty(txtPassword.Password) ||
                cmbRole.SelectedItem == null || cmbExperience.SelectedItem == null || cmbPosition.SelectedItem == null)
            {
                MessageBox.Show("Please fill all required fields", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Validate attendance fields
            if (!int.TryParse(txtPresents.Text, out int presents) || presents < 0 ||
                !int.TryParse(txtAbsents.Text, out int absents) || absents < 0 ||
                !int.TryParse(txtSickLeaves.Text, out int sickLeaves) || sickLeaves < 0 ||
                !int.TryParse(txtCasualLeaves.Text, out int casualLeaves) || casualLeaves < 0 ||
                !int.TryParse(txtVacations.Text, out int vacations) || vacations < 0)
            {
                MessageBox.Show("Please enter valid non-negative numbers for attendance fields", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    // Check for duplicate username
                    string checkUsernameQuery = "SELECT COUNT(*) FROM PolicyManagement.dbo.UsersInfo WHERE Username = @Username";
                    using (SqlCommand command = new SqlCommand(checkUsernameQuery, connection))
                    {
                        command.Parameters.AddWithValue("@Username", txtUsername.Text);
                        int usernameCount = (int)command.ExecuteScalar();
                        if (usernameCount > 0)
                        {
                            MessageBox.Show("This username is already taken. Please choose a different username.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                    }

                    // Generate position ID and hash password
                    string position = cmbPosition.SelectedItem.ToString();
                    string experience = cmbExperience.SelectedItem.ToString();
                    string positionId = GeneratePositionId(position, experience);

                    string salt = Guid.NewGuid().ToString();
                    string passwordHash = HashPassword(txtPassword.Password, salt);

                    // Insert new employee into database
                    string insertQuery = @"
INSERT INTO PolicyManagement.dbo.UsersInfo 
    (Username, PasswordHash, Salt, Role, Position, PositionId, FirstName, LastName, Email, PhoneNumber, 
     Presents, Absents, SickLeaves, CasualLeaves, Vacations, Experience, IsActive, TwoFactorEnabled, TwoFactorSecret, 
     CreatedDate, ProfileImage)
VALUES 
    (@Username, @PasswordHash, @Salt, @Role, @Position, @PositionId, @FirstName, @LastName, @Email, @PhoneNumber, 
     @Presents, @Absents, @SickLeaves, @CasualLeaves, @Vacations, @Experience, 1, 0, NULL, GETDATE(), @ProfileImage);
SELECT SCOPE_IDENTITY();";

                    using (SqlCommand command = new SqlCommand(insertQuery, connection))
                    {
                        command.Parameters.AddWithValue("@Username", txtUsername.Text);
                        command.Parameters.AddWithValue("@PasswordHash", passwordHash);
                        command.Parameters.AddWithValue("@Salt", salt);
                        command.Parameters.AddWithValue("@Role", cmbRole.SelectedItem.ToString());
                        command.Parameters.AddWithValue("@Position", position);
                        command.Parameters.AddWithValue("@PositionId", positionId);
                        command.Parameters.AddWithValue("@FirstName", txtFirstName.Text);
                        command.Parameters.AddWithValue("@LastName", txtLastName.Text);
                        command.Parameters.AddWithValue("@Email", txtEmail.Text);
                        command.Parameters.AddWithValue("@PhoneNumber", txtPhone.Text);
                        command.Parameters.AddWithValue("@Presents", presents);
                        command.Parameters.AddWithValue("@Absents", absents);
                        command.Parameters.AddWithValue("@SickLeaves", sickLeaves);
                        command.Parameters.AddWithValue("@CasualLeaves", casualLeaves);
                        command.Parameters.AddWithValue("@Vacations", vacations);
                        command.Parameters.AddWithValue("@Experience", experience);
                        command.Parameters.AddWithValue("@ProfileImage", profileImagePath ?? (object)DBNull.Value);

                        Id = Convert.ToInt32(command.ExecuteScalar());

                        Dispatcher.Invoke(() =>
                        {
                            TwoFAPanel.Visibility = Visibility.Visible; // Show 2FA panel
                            RegistrationPanel.Visibility = Visibility.Collapsed; // Hide registration panel
                            txtNewUserId.Text = Id.ToString();
                            txt2FACode.Clear();
                            QRCodeImage.Source = null;
                            txt2FACode.Visibility = Visibility.Visible;
                        });

                        MessageBox.Show("Employee registered successfully. Please set up 2FA by clicking 'Generate QR Code'.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
            {
                MessageBox.Show("A duplicate username was detected. Please choose a different username.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error registering employee: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Generate PositionId based on position and experience
        private string GeneratePositionId(string position, string experience)
        {
            if (positionIdMapping.TryGetValue((position, experience), out int positionId))
            {
                return positionId.ToString();
            }
            return "1"; // Default fallback
        }

        // Hash password with salt
        private string HashPassword(string password, string salt)
        {
            using (var sha256 = System.Security.Cryptography.SHA256.Create())
            {
                var hashedBytes = sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password + salt));
                return BitConverter.ToString(hashedBytes).Replace("-", "").ToLower();
            }
        }

        // Set up 2FA for the new employee
        private void BtnSetup2FA_Click(object sender, RoutedEventArgs e)
        {
            if (!Id.HasValue)
            {
                MessageBox.Show("Invalid User ID. Please register the employee again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Dispatcher.Invoke(() =>
                {
                    TwoFAPanel.Visibility = Visibility.Collapsed;
                    RegistrationPanel.Visibility = Visibility.Visible;
                });
                ClearRegistrationForm();
                return;
            }

            string secretKey = GenerateSecretKey();

            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    // Update user's 2FA secret key
                    string query = "UPDATE PolicyManagement.dbo.UsersInfo SET TwoFactorSecret = @SecretKey WHERE Id = @Id";
                    using (SqlCommand command = new SqlCommand(query, connection))
                    {
                        command.Parameters.AddWithValue("@Id", Id.Value);
                        command.Parameters.AddWithValue("@SecretKey", secretKey);

                        connection.Open();
                        command.ExecuteNonQuery();
                    }
                }

                string email = GetUserEmail(Id.Value);
                string issuer = "Policy Management System";
                string qrCodeUrl = GenerateQRCodeUrl(issuer, email, secretKey);
                ShowQRCode(qrCodeUrl);

                Dispatcher.Invoke(() =>
                {
                    txt2FACode.Visibility = Visibility.Visible;
                    btnVerify2FA.IsEnabled = true;
                });

                MessageBox.Show("Scan the QR code with Google Authenticator app, then enter the 6-digit code in the provided field and click 'Verify 2FA'.", "2FA Setup", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error setting up 2FA: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Generate a random 2FA secret key
        private string GenerateSecretKey()
        {
            var key = KeyGeneration.GenerateRandomKey(20);
            return Base32Encoding.ToString(key);
        }

        // Get user's email from database
        private string GetUserEmail(int id)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    string query = "SELECT Email FROM PolicyManagement.dbo.UsersInfo WHERE Id = @Id";
                    using (SqlCommand command = new SqlCommand(query, connection))
                    {
                        command.Parameters.AddWithValue("@Id", id);
                        connection.Open();
                        return command.ExecuteScalar()?.ToString() ?? "user@company.com";
                    }
                }
            }
            catch
            {
                return "user@company.com";
            }
        }

        // Generate URL for 2FA QR code
        private string GenerateQRCodeUrl(string issuer, string account, string secretKey)
        {
            return $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secretKey}&issuer={Uri.EscapeDataString(issuer)}";
        }

        // Display QR code for 2FA setup
        private void ShowQRCode(string qrCodeUrl)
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

                Dispatcher.Invoke(() =>
                {
                    QRCodeImage.Source = bitmapImage;
                    QRCodeImage.Visibility = Visibility.Visible;
                });
            }
        }

        // Verify 2FA code
        private void BtnVerify2FA_Click(object sender, RoutedEventArgs e)
        {
            string code = txt2FACode.Text.Trim();

            if (string.IsNullOrEmpty(code) || code.Length != 6 || !code.All(char.IsDigit))
            {
                //MessageBox.Show("Please enter a valid 6-digit numeric code.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                string secretKey = GetTwoFactorSecret(Id.Value);
                if (string.IsNullOrEmpty(secretKey) || !IsValidBase32(secretKey))
                {
                    MessageBox.Show("2FA not properly configured. Please generate the QR code again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    Dispatcher.Invoke(() =>
                    {
                        TwoFAPanel.Visibility = Visibility.Collapsed;
                        RegistrationPanel.Visibility = Visibility.Visible;
                    });
                    ClearRegistrationForm();
                    return;
                }

                var totp = new Totp(Base32Encoding.ToBytes(secretKey));
                if (totp.VerifyTotp(code, out long timeStepMatched, new VerificationWindow(2, 2)))
                {
                    using (SqlConnection connection = new SqlConnection(connectionString))
                    {
                        // Enable 2FA for the user
                        string query = "UPDATE PolicyManagement.dbo.UsersInfo SET TwoFactorEnabled = 1 WHERE Id = @Id";
                        using (SqlCommand command = new SqlCommand(query, connection))
                        {
                            command.Parameters.AddWithValue("@Id", Id.Value);
                            connection.Open();
                            command.ExecuteNonQuery();
                        }
                    }

                    MessageBox.Show("2FA verification successful! Employee registration complete.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);

                    Dispatcher.Invoke(() =>
                    {
                        TwoFAPanel.Visibility = Visibility.Collapsed;
                        RegistrationPanel.Visibility = Visibility.Visible;
                    });
                    ClearRegistrationForm();
                    Id = null; // Reset after successful verification
                    LoadEmployeeData(); // Refresh employee list
                }
                else
                {
                    MessageBox.Show("Invalid verification code. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error verifying 2FA: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Get 2FA secret key from database
        private string GetTwoFactorSecret(int id)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    string query = "SELECT TwoFactorSecret FROM PolicyManagement.dbo.UsersInfo WHERE Id = @Id";
                    using (SqlCommand command = new SqlCommand(query, connection))
                    {
                        command.Parameters.AddWithValue("@Id", id);
                        connection.Open();
                        return command.ExecuteScalar()?.ToString();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        // Validate Base32 string for 2FA secret
        private bool IsValidBase32(string input)
        {
            const string base32Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            return !string.IsNullOrEmpty(input) && input.All(c => base32Chars.Contains(c));
        }

        // Clear the registration form
        private void ClearRegistrationForm()
        {
            txtFirstName.Clear();
            txtLastName.Clear();
            txtEmail.Clear();
            txtPhone.Clear();
            txtUsername.Clear();
            txtPassword.Clear();
            cmbRole.SelectedIndex = 0;
            cmbExperience.SelectedIndex = 0;
            cmbPosition.SelectedIndex = 0;
            txtPresents.Text = "0";
            txtAbsents.Text = "0";
            txtSickLeaves.Text = "0";
            txtCasualLeaves.Text = "0";
            txtVacations.Text = "0";
            imgProfilePreview.Source = null;
            imgProfilePreview.Visibility = Visibility.Visible;
            profileImagePath = null;
            txt2FACode.Clear();
            QRCodeImage.Source = null;
            txtNewUserId.Clear();
            Id = null; // Reset the ID
        }
    }

    // Class to represent a column in the Excel template
    public class TemplateColumn
    {
        public string Name { get; set; }
        public string SampleValue { get; set; }
    }
}