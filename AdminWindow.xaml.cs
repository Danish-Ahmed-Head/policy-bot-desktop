using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.Firestore;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Timers;

namespace bot
{
    public partial class AdminWindow : Window
    {
        private readonly FirestoreDb _firestoreDb;
        private string _selectedCollection;
        private const string CredentialsPath = @"C:\Users\danis\Downloads\Policy\Policy\serviceAccountKey.json";
        private readonly List<string> _knownCollections = new List<string>
        {
            "AccidentalCoverage", "Anti-Drug", "Anti-Harrasment", "Appraisal", "Bonus",
            "CarBuying", "ChildDaycare", "CompanyCarProvision", "ConflictOfInterest",
            "CrisisLeave", "DataProtection", "EducationalBenefits", "EmployeeRecognitionProgram",
            "FamilyMedicalBenefits", "FoodAllowance", "FuelAllowance", "Grievance", "Health",
            "LeavePolicy", "Loan", "MedicalPolicy", "MentorshipProgram", "PrivelegedInformation",
            "PromotionDemotion", "ProvidentFund", "Resignation", "RetentionBonus",
            "RetirementBenefitsforFamily", "RetirementPlan", "Suspension",
            "TrainingAndDevelopment", "Transfer", "TransitionSupport", "TravelReimbursement",
            "Vacation", "WorkFromHome"
        };
        private readonly string connectionString = "Server=DANISH;Database=PolicyManagement;Integrated Security=True;";
        private readonly string firestoreProjectId = "policy-b021b";
        private DynamicFirestoreToSqlSync _firestoreSync;
        private PolicySyncManager _syncManager;
        private SqlChangeDetector _sqlDetector;
        private Timer _syncTimer;
        private bool _syncInitializedSuccessfully;

        public AdminWindow(string username, string role)
        {
            InitializeComponent();
            Loaded += AdminWindow_Loaded;
            try
            {
                if (!File.Exists(CredentialsPath))
                    throw new InvalidOperationException("Service account key file not found at " + CredentialsPath);

                var credential = GoogleCredential.FromFile(CredentialsPath);
                _firestoreDb = new FirestoreDbBuilder
                {
                    ProjectId = "policy-b021b",
                    Credential = credential
                }.Build();
                InitializeSyncServices();
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: AdminWindow initialization failed: {ex.Message}\n");
                ShowErrorMessage("Unable to connect to the database. Please check your internet connection and ensure the service account key file is valid.", ex);
                Close();
            }
        }

        private void InitializeSyncServices()
        {
            try
            {
                var credentialsPath = Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS");
                if (string.IsNullOrEmpty(credentialsPath) || !File.Exists(credentialsPath))
                {
                    throw new InvalidOperationException("GOOGLE_APPLICATION_CREDENTIALS environment variable is not set or points to an invalid file.");
                }

                _firestoreSync = new DynamicFirestoreToSqlSync(firestoreProjectId, connectionString);
                _syncManager = new PolicySyncManager(firestoreProjectId, connectionString);
                _sqlDetector = new SqlChangeDetector(connectionString, _syncManager);

                Task.Run(() => _syncManager.InitializeFirestoreListenersAsync()).ContinueWith(t =>
                {
                    if (t.Exception != null)
                        File.AppendAllText("sync_errors.log", $"{DateTime.Now}: InitializeFirestoreListenersAsync failed: {t.Exception.Message}\n");
                });

                _syncTimer = new Timer(300000);
                _syncTimer.Elapsed += async (s, e) =>
                {
                    try
                    {
                        await _sqlDetector.CheckForChangesAsync();
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText("sync_errors.log", $"{DateTime.Now}: SQL sync timer failed: {ex.Message}\n");
                    }
                };
                _syncTimer.Start();
                _syncInitializedSuccessfully = true;
                LogToFile("Sync services initialized successfully.");
            }
            catch (Exception ex)
            {
                _syncInitializedSuccessfully = false;
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Failed to initialize sync services: {ex.Message}.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: InitializeSyncServices failed: {ex.Message}\n");
                LogToFile($"Failed to initialize sync services: {ex.Message}");
            }
        }

        private void LogToFile(string message)
        {
            try
            {
                string logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "connection_log.txt");
                File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}: [AdminWindow] {message}\n");
            }
            catch
            {
                // Ignore logging errors
            }
        }

        private async void AdminWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadCollections();
        }

        private async Task LoadCollections(string searchText = "")
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Loading collections...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                var collectionIds = _knownCollections
                    .Where(id => string.IsNullOrEmpty(searchText) || id.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(id => id)
                    .ToList();

                var metadataCollection = _firestoreDb.Collection("collections_metadata");
                var snapshot = await metadataCollection.GetSnapshotAsync(cts.Token);
                var metadataCollectionIds = snapshot.Documents
                    .Select(doc => doc.Id)
                    .Where(id => !collectionIds.Contains(id))
                    .ToList();
                collectionIds.AddRange(metadataCollectionIds);
                collectionIds = collectionIds.OrderBy(id => id).Distinct().ToList();

                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Loaded {collectionIds.Count} collections: {string.Join(", ", collectionIds)}\n");

                await Dispatcher.InvokeAsync(() =>
                {
                    PolicyListBox.ItemsSource = collectionIds;
                    StatusBarText.Text = collectionIds.Any() ? "Ready" : "No collections found. Click 'Add New Collection' to create one.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error loading collections: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage("Failed to load collections. Please check your internet connection or verify that collections exist in the database.", ex);
                    StatusBarText.Text = "Error loading collections.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
            }
        }

        private void btnMinimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void btnMaximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string searchText = SearchTextBox.Text.Trim();
            await LoadCollections(searchText);
        }

        private async void PolicyListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _selectedCollection = PolicyListBox.SelectedItem as string;
            await Dispatcher.InvokeAsync(() =>
            {
                UpdatePolicyButton.IsEnabled = !string.IsNullOrEmpty(_selectedCollection);
                InsertNewDataButton.IsEnabled = !string.IsNullOrEmpty(_selectedCollection);
                DownloadDataButton.IsEnabled = !string.IsNullOrEmpty(_selectedCollection);
            });

            if (!string.IsNullOrEmpty(_selectedCollection))
            {
                await LoadCollectionData(_selectedCollection);
            }
        }

        private async Task LoadCollectionData(string collectionId)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Loading collection data...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                var collection = _firestoreDb.Collection(collectionId);
                var allDocuments = new List<Dictionary<string, object>>();
                string lastDocId = null;

                while (true)
                {
                    var query = collection.OrderBy("md_id");
                    if (lastDocId != null)
                    {
                        var lastDocSnapshot = await collection.Document(lastDocId).GetSnapshotAsync(cts.Token);
                        query = query.StartAfter(lastDocSnapshot);
                    }
                    query = query.Limit(500);
                    var snapshot = await query.GetSnapshotAsync(cts.Token);
                    if (!snapshot.Documents.Any())
                        break;

                    allDocuments.AddRange(snapshot.Documents.Select(doc => doc.ToDictionary()));
                    lastDocId = snapshot.Documents.Last().Id;
                }

                var dataList = allDocuments
                    .Select(dict => dict.ToDictionary(kvp => kvp.Key, kvp => ConvertFirestoreValue(kvp.Value)))
                    .ToList();

                DataTable dataTable = new DataTable();
                if (dataList.Any())
                {
                    var firstDoc = dataList[0];
                    foreach (var key in firstDoc.Keys.OrderBy(k => k))
                    {
                        dataTable.Columns.Add(key);
                    }
                    foreach (var doc in dataList)
                    {
                        var row = dataTable.NewRow();
                        foreach (var kvp in doc)
                        {
                            row[kvp.Key] = kvp.Value != null ? kvp.Value.ToString() : "";
                        }
                        dataTable.Rows.Add(row);
                    }
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    PolicyDataGrid.ItemsSource = dataTable.DefaultView;
                    StatusBarText.Text = dataList.Any() ? $"Loaded {dataList.Count} documents" : "No documents found in collection.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });

                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Loaded {dataList.Count} documents from {collectionId}\n");
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error loading collection data for {collectionId}: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage($"Failed to load data for collection '{collectionId}'. Please verify the collection exists and try again.", ex);
                    StatusBarText.Text = "Error loading data.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
            }
        }

        private async void AddNewPolicy_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "JSON Files *(.json)|*.json",
                Title = "Select a JSON File for New Collection"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                string jsonFilePath = openFileDialog.FileName;
                await CreateCollection(jsonFilePath);
            }
        }

        private async Task<bool> CreateCollection(string jsonFilePath)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Creating new collection...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                if (!ValidateJsonFile(jsonFilePath, out var policyData))
                {
                    await Dispatcher.InvokeAsync(() => ProgressBar.Visibility = Visibility.Hidden);
                    return false;
                }

                string collectionId = Path.GetFileNameWithoutExtension(jsonFilePath);
                if (!ValidateCollectionId(collectionId, out string error))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowErrorMessage($"The collection name '{collectionId}' is invalid: {error} Please use a file name without slashes or dots.", null);
                        ProgressBar.Visibility = Visibility.Hidden;
                    });
                    return false;
                }

                var metadataDoc = _firestoreDb.Collection("collections_metadata").Document(collectionId);
                var snapshot = await metadataDoc.GetSnapshotAsync();
                if (snapshot.Exists)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowErrorMessage($"A collection named '{collectionId}' already exists. Please use a different file name or update the existing collection.", null);
                        ProgressBar.Visibility = Visibility.Hidden;
                    });
                    return false;
                }

                if (!ValidateDuplicateIds(policyData, out error))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowErrorMessage($"The JSON file contains duplicate 'md_id' values: {error}. Each document must have a unique 'md_id'.", null);
                        ProgressBar.Visibility = Visibility.Hidden;
                    });
                    return false;
                }

                var collection = _firestoreDb.Collection(collectionId);
                await WriteBatchAsync(collection, policyData);

                await metadataDoc.SetAsync(new { CreatedAt = Timestamp.FromDateTime(DateTime.UtcNow) });

                await Dispatcher.InvokeAsync(() =>
                {
                    ShowSuccessMessage($"Collection '{collectionId}' created successfully!");
                    StatusBarText.Text = "Ready";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                await LoadCollections();
                Console.WriteLine($"✅ New collection created: {collectionId}");
                return true;
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error creating collection: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage("Failed to create collection. Please check your internet connection, verify the JSON file, and try again.", ex);
                    StatusBarText.Text = "Error creating collection.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"❌ Error creating collection: {ex.Message}");
                return false;
            }
        }

        private async void InsertNewData_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedCollection)) return;

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "JSON Files (*.json)|*.json",
                Title = "Select a JSON File to Insert Data"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                string jsonFilePath = openFileDialog.FileName;
                if (await InsertNewData(jsonFilePath))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowSuccessMessage($"New data inserted into '{_selectedCollection}' successfully!");
                    });
                    await LoadCollectionData(_selectedCollection);
                }
            }
        }

        private async Task<bool> InsertNewData(string jsonFilePath)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Inserting new data...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                if (!ValidateJsonFile(jsonFilePath, out var policyData))
                {
                    await Dispatcher.InvokeAsync(() => ProgressBar.Visibility = Visibility.Hidden);
                    return false;
                }

                if (!ValidateDuplicateIds(policyData, out string error))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowErrorMessage($"The JSON file contains duplicate 'md_id' values: {error}. Each document must have a unique 'md_id'.", null);
                        ProgressBar.Visibility = Visibility.Hidden;
                    });
                    return false;
                }

                var collection = _firestoreDb.Collection(_selectedCollection);
                await WriteBatchAsync(collection, policyData);

                await Dispatcher.InvokeAsync(() =>
                {
                    StatusBarText.Text = "Ready";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"✅ New data inserted to: {_selectedCollection}");
                return true;
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error inserting new data: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage($"Failed to insert data into '{_selectedCollection}'. Please check your internet connection, verify the JSON file, and try again.", ex);
                    StatusBarText.Text = "Error inserting data.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"❌ Error inserting data: {ex.Message}");
                return false;
            }
        }

        private async void UpdatePolicy_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedCollection)) return;

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "JSON Files (*.json)|*.json",
                Title = "Select a JSON File to Update Collection"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                string jsonFilePath = openFileDialog.FileName;
                if (await UpdateCollection(jsonFilePath))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowSuccessMessage($"Collection '{_selectedCollection}' updated successfully!");
                    });
                    await LoadCollectionData(_selectedCollection);
                }
            }
        }

        private async Task<bool> UpdateCollection(string jsonFilePath)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Updating collection...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                if (!ValidateJsonFile(jsonFilePath, out var policyData))
                {
                    await Dispatcher.InvokeAsync(() => ProgressBar.Visibility = Visibility.Hidden);
                    return false;
                }

                if (!ValidateDuplicateIds(policyData, out string error))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowErrorMessage($"The JSON file contains duplicate 'md_id' values: {error}. Each document must have a unique 'md_id'.", null);
                        ProgressBar.Visibility = Visibility.Hidden;
                    });
                    return false;
                }

                var collection = _firestoreDb.Collection(_selectedCollection);
                await WriteBatchAsync(collection, policyData, merge: true);

                await Dispatcher.InvokeAsync(() =>
                {
                    StatusBarText.Text = "Ready";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"✅ Collection updated: {_selectedCollection}");
                return true;
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error updating collection: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage($"Failed to update collection '{_selectedCollection}'. Please check your internet connection, verify the JSON file, and try again.", ex);
                    StatusBarText.Text = "Error updating collection.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"❌ Error updating collection: {ex.Message}");
                return false;
            }
        }

        private async void DownloadData_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedCollection)) return;

            SaveFileDialog saveFileDialog = new SaveFileDialog
            {
                Filter = "JSON Files (*.json)|*.json",
                Title = "Save Collection Data"
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                string saveFilePath = saveFileDialog.FileName;
                await ExportCollectionData(_selectedCollection, saveFilePath);
            }
        }

        private async Task ExportCollectionData(string collectionId, string filePath)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StatusBarText.Text = "Downloading data...";
                ProgressBar.Visibility = Visibility.Visible;
            });
            try
            {
                var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                var collection = _firestoreDb.Collection(collectionId);
                var allDocuments = new List<Dictionary<string, object>>();
                string lastDocId = null;

                while (true)
                {
                    var query = collection.OrderBy("md_id");
                    if (lastDocId != null)
                    {
                        var lastDocSnapshot = await collection.Document(lastDocId).GetSnapshotAsync(cts.Token);
                        query = query.StartAfter(lastDocSnapshot);
                    }
                    query = query.Limit(500);
                    var snapshot = await query.GetSnapshotAsync(cts.Token);
                    if (!snapshot.Documents.Any())
                        break;

                    allDocuments.AddRange(snapshot.Documents.Select(doc => doc.ToDictionary()));
                    lastDocId = snapshot.Documents.Last().Id;
                }

                string jsonData = JsonConvert.SerializeObject(allDocuments, Formatting.Indented);
                File.WriteAllText(filePath, jsonData);

                await Dispatcher.InvokeAsync(() =>
                {
                    ShowSuccessMessage($"Data from '{collectionId}' downloaded successfully!");
                    StatusBarText.Text = "Ready";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"✅ Data downloaded from: {collectionId}");
            }
            catch (Exception ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Error downloading data: {ex.Message}\n");
                await Dispatcher.InvokeAsync(() =>
                {
                    ShowErrorMessage($"Failed to download data from '{collectionId}'. Please check your internet connection and try again.", ex);
                    StatusBarText.Text = "Error downloading data.";
                    ProgressBar.Visibility = Visibility.Hidden;
                });
                Console.WriteLine($"❌ Error downloading data: {ex.Message}");
            }
        }

        private async void SyncMetadata_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_syncInitializedSuccessfully || _firestoreSync == null)
                {
                    Dispatcher.Invoke(() =>
                        MessageBox.Show("Sync services are not initialized. Check sync_errors.log for details.", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                    );
                    LogToFile("Sync services not initialized during SyncMetadata_Click.");
                    return;
                }

                SyncMetadataButton.IsEnabled = false;
                await _firestoreSync.SyncMetadataAsync();
                Dispatcher.Invoke(() =>
                    MessageBox.Show("Metadata sync completed successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information)
                );
                LogToFile("Metadata sync completed successfully.");
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show($"Sync failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error)
                );
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: SyncMetadata_Click failed: {ex.Message}\n");
                LogToFile($"SyncMetadata_Click failed: {ex.Message}");
            }
            finally
            {
                SyncMetadataButton.IsEnabled = true;
            }
        }

        private async Task WriteBatchAsync(CollectionReference collection, List<Dictionary<string, object>> policyData, bool merge = false)
        {
            var batches = policyData.Chunk(500).ToList();
            var tasks = batches.Select(async chunk =>
            {
                var batch = _firestoreDb.StartBatch();
                foreach (var row in chunk)
                {
                    if (!ValidateDocumentData(row, collection.Id, out string error))
                        throw new Exception(error);
                    if (!row.ContainsKey("md_id"))
                        throw new Exception("Each document must have an 'md_id' field");
                    string docId = row["md_id"] != null ? row["md_id"].ToString() : null;
                    if (!ValidateDocumentId(docId, out error))
                        throw new Exception(error);
                    var docRef = collection.Document(docId);
                    if (merge)
                        batch.Set(docRef, row, SetOptions.MergeAll);
                    else
                        batch.Set(docRef, row);
                }
                await batch.CommitAsync();
            });
            await Task.WhenAll(tasks);
        }

        private bool ValidateJsonFile(string filePath, out List<Dictionary<string, object>> policyData)
        {
            policyData = null;
            try
            {
                string jsonData = File.ReadAllText(filePath);
                policyData = JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(jsonData);
                if (policyData == null || !policyData.Any())
                {
                    ShowErrorMessage("The JSON file is invalid. It must contain a list of objects, each with an 'md_id' field.", null);
                    return false;
                }
                return true;
            }
            catch (JsonException ex)
            {
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Invalid JSON file: {ex.Message}\n");
                ShowErrorMessage("The JSON file is invalid. Please ensure it is a valid JSON file containing a list of objects with unique 'md_id' values.", ex);
                return false;
            }
        }

        private bool ValidateCollectionId(string collectionId, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(collectionId))
            {
                error = "Collection name cannot be empty.";
                return false;
            }
            if (collectionId.Contains("/") || collectionId.Contains("."))
            {
                error = "Collection name cannot contain slashes or dots.";
                return false;
            }
            if (collectionId.Length > 1500)
            {
                error = "Collection name exceeds maximum length of 1500 characters.";
                return false;
            }
            return true;
        }

        private bool ValidateDocumentId(string docId, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(docId))
            {
                error = "Document ID cannot be empty.";
                return false;
            }
            if (docId.Contains("/"))
            {
                error = "Document ID cannot contain slashes.";
                return false;
            }
            if (docId.Length > 1500)
            {
                error = "Document ID exceeds maximum length of 1500 characters.";
                return false;
            }
            return true;
        }

        private bool ValidateDocumentData(Dictionary<string, object> data, string collectionId, out string error)
        {
            error = null;
            foreach (var key in data.Keys)
            {
                if (string.IsNullOrEmpty(key) || key.Contains(".") || key.Contains("/"))
                {
                    error = $"Invalid field name '{key}' in collection '{collectionId}'. Field names cannot be empty or contain dots or slashes.";
                    return false;
                }
            }
            foreach (var kvp in data)
            {
                if (!IsValidFirestoreType(kvp.Value))
                {
                    error = $"Invalid data type for field '{kvp.Key}' in collection '{collectionId}'. Supported types are text, numbers, booleans, null, arrays, and objects.";
                    return false;
                }
            }
            string json = JsonConvert.SerializeObject(data);
            if (json.Length > 1_000_000)
            {
                error = $"Document in collection '{collectionId}' is too large (over 1 MB).";
                return false;
            }
            return true;
        }

        private bool ValidateDuplicateIds(List<Dictionary<string, object>> policyData, out string error)
        {
            error = null;
            var ids = new HashSet<string>();
            foreach (var row in policyData)
            {
                if (!row.ContainsKey("md_id") || row["md_id"] == null)
                    continue;
                string id = row["md_id"].ToString();
                if (!ids.Add(id))
                {
                    error = $"Duplicate md_id '{id}' found.";
                    return false;
                }
            }
            return true;
        }

        private bool IsValidFirestoreType(object value)
        {
            if (value == null) return true;
            if (value is string || value is bool || value is int || value is long || value is double || value is float) return true;
            if (value is IList || value is IDictionary<string, object>) return true;
            if (value is JArray || value is JObject) return true;
            return false;
        }

        private object ConvertFirestoreValue(object value)
        {
            if (value == null) return DBNull.Value;
            if (value is Timestamp) return ((Timestamp)value).ToDateTime();
            if (value is GeoPoint) return $"({((GeoPoint)value).Latitude}, {((GeoPoint)value).Longitude})";
            if (value is DocumentReference) return ((DocumentReference)value).Path;
            if (value is IList) return string.Join(",", (IList)value);
            if (value is IDictionary<string, object>) return JsonConvert.SerializeObject((IDictionary<string, object>)value);
            return value;
        }

        private void ShowErrorMessage(string message, Exception ex)
        {
            if (ex != null)
                File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Technical error: {ex.Message}\n");
            MessageBox.Show(message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void ShowSuccessMessage(string message)
        {
            MessageBox.Show(message, "Success", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            MainWindow mainWindow = new MainWindow();
            mainWindow.Show();
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            try
            {
                if (_syncTimer != null)
                {
                    _syncTimer.Stop();
                    _syncTimer.Dispose();
                    LogToFile("Sync timer disposed.");
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Error during cleanup in OnClosed: {ex.Message}");
            }
        }
    }

    public static class EnumerableExtensions
    {
        public static IEnumerable<IEnumerable<T>> Chunk<T>(this IEnumerable<T> source, int chunkSize)
        {
            for (int i = 0; i < source.Count(); i += chunkSize)
            {
                yield return source.Skip(i).Take(chunkSize);
            }
        }
    }
}