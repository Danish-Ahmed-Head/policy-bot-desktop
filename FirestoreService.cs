using Google.Cloud.Firestore;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace bot.Services
{
    public class FirestoreService
    {
        private readonly FirestoreDb _firestoreDb;

        public FirestoreService(string projectId)
        {
            _firestoreDb = FirestoreDb.Create(projectId);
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
                    policies.Add(doc.ToDictionary());
                }
            }

            return policies;
        }
    }
}