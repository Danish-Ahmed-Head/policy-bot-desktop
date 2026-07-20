using Google.Cloud.Firestore;
using Google.Apis.Auth.OAuth2;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Threading.Tasks;

namespace bot
{
    public class PolicySyncManager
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

        public PolicySyncManager(string firestoreProjectId, string sqlConnectionString)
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
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: PolicySyncManager initialization failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task InitializeFirestoreListenersAsync()
        {
            try
            {
                foreach (var collectionId in _collections)
                {
                    var collection = _firestoreDb.Collection(collectionId);
                    collection.Listen(async snapshot =>
                    {
                        try
                        {
                            foreach (var change in snapshot.Changes)
                            {
                                var data = change.Document.ToDictionary();
                                if (!data.ContainsKey("md_id") || !data.ContainsKey("Version") || !data.ContainsKey("PositionId"))
                                    continue;

                                var mdId = Convert.ToInt32(data["md_id"]);
                                var version = data["Version"].ToString();
                                var positionId = Convert.ToInt32(data["PositionId"]);
                                var effectiveDate = data.ContainsKey("EffectiveDate")
                                    ? Convert.ToDateTime(data["EffectiveDate"])
                                    : DateTime.Today;
                                var description = data.ContainsKey("LoanPurpose")
                                    ? $"Policy: {data["LoanPurpose"]}"
                                    : data.ContainsKey("Role") && data.ContainsKey("ExperienceRange")
                                        ? $"Policy for {data["Role"]} ({data["ExperienceRange"]})"
                                        : $"Default policy for {collectionId}";

                                using (var sqlConnection = new SqlConnection(_sqlConnectionString))
                                {
                                    await sqlConnection.OpenAsync();
                                    var query = @"
                                        MERGE INTO PolicyMetadata AS target
                                        USING (SELECT @md_id AS md_id) AS source
                                        ON target.md_id = source.md_id
                                        WHEN MATCHED THEN
                                            UPDATE SET
                                                CollectionName = @CollectionName,
                                                Version = @Version,
                                                EffectiveDate = @EffectiveDate,
                                                Description = @Description,
                                                PositionId = @PositionId,
                                                UpdatedAt = @UpdatedAt
                                        WHEN NOT MATCHED THEN
                                            INSERT (md_id, CollectionName, Version, EffectiveDate, Description, PositionId, CreatedAt, UpdatedAt)
                                            VALUES (@md_id, @CollectionName, @Version, @EffectiveDate, @Description, @PositionId, @CreatedAt, @UpdatedAt);";

                                    using (var command = new SqlCommand(query, sqlConnection))
                                    {
                                        command.Parameters.AddWithValue("@md_id", mdId);
                                        command.Parameters.AddWithValue("@CollectionName", collectionId);
                                        command.Parameters.AddWithValue("@Version", version);
                                        command.Parameters.AddWithValue("@EffectiveDate", effectiveDate);
                                        command.Parameters.AddWithValue("@Description", description);
                                        command.Parameters.AddWithValue("@PositionId", positionId);
                                        command.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow);
                                        command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow);

                                        await command.ExecuteNonQueryAsync();
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: Firestore listener for {collectionId} failed: {ex.Message}\n");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: InitializeFirestoreListenersAsync failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task UpdateFirestoreFromSqlAsync(int mdId, string collectionName, string version, DateTime effectiveDate, string description, int? positionId)
        {
            try
            {
                if (!_collections.Contains(collectionName))
                    throw new ArgumentException($"Invalid collection name: {collectionName}");

                var docRef = _firestoreDb.Collection(collectionName).Document(mdId.ToString());
                var updates = new Dictionary<string, object>
        {
            { "md_id", mdId },
            { "Version", version },
            { "EffectiveDate", effectiveDate },
            { "Description", description }
        };
                if (positionId.HasValue)
                    updates["PositionId"] = positionId.Value;

                await docRef.SetAsync(updates, SetOptions.MergeAll);
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: UpdateFirestoreFromSqlAsync failed for md_id {mdId}: {ex.Message}\n");
                throw;
            }
        }
    }
}