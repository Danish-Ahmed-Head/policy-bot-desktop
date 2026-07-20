using Google.Cloud.Firestore;
using Google.Apis.Auth.OAuth2;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Threading.Tasks;
using System.Linq;

namespace bot
{
    public class DynamicFirestoreToSqlSync
    {
        private readonly FirestoreDb _firestoreDb;
        private readonly string _sqlConnectionString;
        private readonly List<string> _collections = new List<string>
        {
            "AccidentalCoverage",
            "Anti-Drug",
            "Anti-Harrasment",
            "Appraisal",
            "Bonus",
            "CarBuying",
            "ChildDaycare",
            "CompanyCarProvision",
            "ConflictOfInterest",
            "CrisisLeave",
            "DataProtection",
            "EducationalBenefits",
            "EmployeeRecognitionProgram",
            "FamilyMedicalBenefits",
            "FoodAllowance",
            "FuelAllowance",
            "Grievance",
            "Health",
            "LeavePolicy",
            "Loan",
            "MedicalPolicy",
            "MentorshipProgram",
            "PrivelegedInformation",
            "PromotionDemotion",
            "ProvidentFund",
            "Resignation",
            "RetentionBonus",
            "RetirementBenefitsforFamily",
            "RetirementPlan",
            "Suspension",
            "TrainingAndDevelopment",
            "Transfer",
            "TransitionSupport",
            "TravelReimbursement",
            "Vacation",
            "WorkFromHome"
    
        };

        public DynamicFirestoreToSqlSync(string firestoreProjectId, string sqlConnectionString)
        {
            try
            {
                string credentialsPath = @"C:\Users\danis\Downloads\Policy\Policy\serviceAccountKey.json";
                if (!System.IO.File.Exists(credentialsPath))
                    throw new InvalidOperationException($"Service account key file not found at {credentialsPath}");

                var credential = GoogleCredential.FromFile(credentialsPath);
                _firestoreDb = new FirestoreDbBuilder
                {
                    ProjectId = firestoreProjectId,
                    Credential = credential
                }.Build();
                _sqlConnectionString = sqlConnectionString;
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: DynamicFirestoreToSqlSync initialization failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task<bool> TestFirestoreConnectionAsync()
        {
            try
            {
                var snapshot = await _firestoreDb.Collection("Loan").Limit(1).GetSnapshotAsync();
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Firestore connection test successful.\n");
                return snapshot.Documents.Any();
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: TestFirestoreConnectionAsync failed: {ex.Message}\n");
                return false;
            }
        }

        public async Task SyncMetadataAsync()
        {
            const int maxRetries = 3;
            const int delayMs = 1000;

            try
            {
                using (var sqlConnection = new SqlConnection(_sqlConnectionString))
                {
                    await sqlConnection.OpenAsync();

                    foreach (var collectionId in _collections)
                    {
                        for (int attempt = 1; attempt <= maxRetries; attempt++)
                        {
                            try
                            {
                                var collection = _firestoreDb.Collection(collectionId);
                                var snapshot = await collection.GetSnapshotAsync();
                                foreach (var doc in snapshot.Documents)
                                {
                                    var data = doc.ToDictionary();
                                    if (!data.ContainsKey("md_id") || !data.ContainsKey("Version"))
                                        continue;

                                    var mdId = Convert.ToInt32(data["md_id"]);
                                    var version = data["Version"].ToString();
                                    var effectiveDate = data.ContainsKey("EffectiveDate")
                                        ? Convert.ToDateTime(data["EffectiveDate"])
                                        : DateTime.Today;
                                    var description = data.ContainsKey("LoanPurpose")
                                        ? $"Policy: {data["LoanPurpose"]}"
                                        : data.ContainsKey("Role") && data.ContainsKey("ExperienceRange")
                                            ? $"Policy for {data["Role"]} ({data["ExperienceRange"]})"
                                            : $"Default policy for {collectionId}";

                                    var insertQuery = @"
                                MERGE INTO PolicyMetadata AS target
                                USING (SELECT @md_id AS md_id) AS source
                                ON target.md_id = source.md_id
                                WHEN MATCHED THEN
                                    UPDATE SET
                                        CollectionName = @CollectionName,
                                        Version = @Version,
                                        EffectiveDate = @EffectiveDate,
                                        Description = @Description,
                                        UpdatedAt = @UpdatedAt
                                WHEN NOT MATCHED THEN
                                    INSERT (md_id, CollectionName, Version, EffectiveDate, Description, CreatedAt, UpdatedAt)
                                    VALUES (@md_id, @CollectionName, @Version, @EffectiveDate, @Description, @CreatedAt, @UpdatedAt);";

                                    using (var command = new SqlCommand(insertQuery, sqlConnection))
                                    {
                                        command.Parameters.AddWithValue("@md_id", mdId);
                                        command.Parameters.AddWithValue("@CollectionName", collectionId);
                                        command.Parameters.AddWithValue("@Version", version);
                                        command.Parameters.AddWithValue("@EffectiveDate", effectiveDate);
                                        command.Parameters.AddWithValue("@Description", description);
                                        command.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow);
                                        command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow);

                                        await command.ExecuteNonQueryAsync();
                                    }
                                }
                                break; // Success, exit retry loop
                            }
                            catch (Exception ex)
                            {
                                if (attempt == maxRetries)
                                    throw new Exception($"Failed to sync collection {collectionId} after {maxRetries} attempts: {ex.Message}");
                                await Task.Delay(delayMs);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: SyncMetadataAsync failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task<string> GetCollectionNameByMdIdAsync(int mdId)
        {
            try
            {
                foreach (var collectionId in _collections)
                {
                    var docRef = _firestoreDb.Collection(collectionId).Document(mdId.ToString());
                    var snapshot = await docRef.GetSnapshotAsync();
                    if (snapshot.Exists)
                    {
                        return collectionId;
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: GetCollectionNameByMdIdAsync failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task<string> GetCollectionNameFromSqlAsync(int mdId)
        {
            try
            {
                using (var sqlConnection = new SqlConnection(_sqlConnectionString))
                {
                    await sqlConnection.OpenAsync();
                    var query = "SELECT CollectionName FROM PolicyMetadata WHERE md_id = @mdId";
                    using (var command = new SqlCommand(query, sqlConnection))
                    {
                        command.Parameters.AddWithValue("@mdId", mdId);
                        var result = await command.ExecuteScalarAsync();
                        return result?.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: GetCollectionNameFromSqlAsync failed: {ex.Message}\n");
                throw;
            }
        }
    }
}