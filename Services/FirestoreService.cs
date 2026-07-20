using Google.Cloud.Firestore;
using Google.Apis.Auth.OAuth2;
using System.Collections.Generic;
using System.Threading.Tasks;
using System;

namespace bot.Services
{
    public class FirestoreService
    {
        private readonly FirestoreDb _firestoreDb;

        public FirestoreService(string projectId)
        {
            try
            {
                string credentialsPath = @"C:\Users\danis\Downloads\Policy\Policy\serviceAccountKey.json";
                if (!System.IO.File.Exists(credentialsPath))
                    throw new InvalidOperationException($"Service account key file not found at {credentialsPath}");

                var credential = GoogleCredential.FromFile(credentialsPath);
                _firestoreDb = new FirestoreDbBuilder
                {
                    ProjectId = projectId,
                    Credential = credential
                }.Build();
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: FirestoreService initialization failed: {ex.Message}\n");
                throw;
            }
        }

        public async Task<List<Dictionary<string, object>>> FetchPoliciesAsync()
        {
            List<Dictionary<string, object>> policies = new List<Dictionary<string, object>>();

            CollectionReference collection = _firestoreDb.Collection("Policy_Documents");
            QuerySnapshot snapshot = await collection.GetSnapshotAsync();

            foreach (DocumentSnapshot doc in snapshot.Documents)
            {
                if (doc.Exists)
                {
                    var policyData = doc.ToDictionary();
                    policyData.Add("firestore_id", doc.Id);
                    policies.Add(policyData);
                }
            }

            return policies;
        }

        public async Task<int> GetPolicyCountAsync()
        {
            CollectionReference collection = _firestoreDb.Collection("Policy_Documents");
            QuerySnapshot snapshot = await collection.GetSnapshotAsync();
            return snapshot.Count;
        }
    }
}