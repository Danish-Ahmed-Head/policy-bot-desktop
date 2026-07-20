using Google.Cloud.Firestore;
using System.Collections.Generic;
using System.Threading.Tasks;

public class FirestoreService
{
    private FirestoreDb _firestoreDb;

    public FirestoreService()
    {
        _firestoreDb = FirestoreDb.Create("your-project-id");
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
