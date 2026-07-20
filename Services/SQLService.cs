using System.Data.SqlClient;
using System;
using System.Collections.Generic;

namespace bot.Services
{
    public class SqlService
    {
        private readonly string _connectionString;

        public SqlService(string connectionString)
        {
            _connectionString = connectionString;
            InitializeDatabase();
        }

        private void InitializeDatabase()
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                // Create tables if they don't exist
                var commands = new[]
                {
                    @"CREATE TABLE IF NOT EXISTS Policies (
                        policy_id NVARCHAR(50) PRIMARY KEY,
                        firestore_id NVARCHAR(50),
                        title NVARCHAR(100),
                        version NVARCHAR(20),
                        effective_date DATETIME,
                        description NVARCHAR(MAX),
                        created_at DATETIME,
                        updated_at DATETIME
                    )",

                    @"CREATE TABLE IF NOT EXISTS PolicySyncAudit (
                        audit_id INT IDENTITY(1,1) PRIMARY KEY,
                        policy_id NVARCHAR(50),
                        sync_time DATETIME,
                        operation NVARCHAR(20),
                        details NVARCHAR(MAX)
                    )"
                };

                foreach (var cmdText in commands)
                {
                    using (var cmd = new SqlCommand(cmdText, conn))
                    {
                        cmd.ExecuteNonQuery();
                    }
                }
            }
        }

        public void InsertPolicy(Dictionary<string, object> policyData)
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    try
                    {
                        // Upsert operation
                        var query = @"
                            IF EXISTS (SELECT 1 FROM Policies WHERE policy_id = @PolicyId)
                                UPDATE Policies SET
                                    title = @Title,
                                    version = @Version,
                                    effective_date = @EffectiveDate,
                                    description = @Description,
                                    updated_at = @UpdatedAt
                                WHERE policy_id = @PolicyId
                            ELSE
                                INSERT INTO Policies (
                                    policy_id, firestore_id, title, version, 
                                    effective_date, description, created_at, updated_at
                                ) VALUES (
                                    @PolicyId, @FirestoreId, @Title, @Version,
                                    @EffectiveDate, @Description, @CreatedAt, @UpdatedAt
                                )";

                        using (var cmd = new SqlCommand(query, conn, transaction))
                        {
                            cmd.Parameters.AddWithValue("@PolicyId", policyData["policy_id"]);
                            cmd.Parameters.AddWithValue("@FirestoreId", policyData["firestore_id"]);
                            cmd.Parameters.AddWithValue("@Title", policyData["title"]);
                            cmd.Parameters.AddWithValue("@Version", policyData["version"]);
                            cmd.Parameters.AddWithValue("@EffectiveDate", policyData["effective_date"]);
                            cmd.Parameters.AddWithValue("@Description", policyData["description"]);
                            cmd.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow);
                            cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow);

                            cmd.ExecuteNonQuery();
                        }

                        // Audit log
                        var auditQuery = @"
                            INSERT INTO PolicySyncAudit (
                                policy_id, sync_time, operation, details
                            ) VALUES (
                                @PolicyId, @SyncTime, @Operation, @Details
                            )";

                        using (var cmd = new SqlCommand(auditQuery, conn, transaction))
                        {
                            cmd.Parameters.AddWithValue("@PolicyId", policyData["policy_id"]);
                            cmd.Parameters.AddWithValue("@SyncTime", DateTime.UtcNow);
                            cmd.Parameters.AddWithValue("@Operation", "SYNC");
                            cmd.Parameters.AddWithValue("@Details", $"Synced policy {policyData["policy_id"]}");

                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public int GetPolicyCount()
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = new SqlCommand("SELECT COUNT(*) FROM Policies", conn))
                {
                    return (int)cmd.ExecuteScalar();
                }
            }
        }

        public Dictionary<string, object> GetPolicyById(string policyId)
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                var query = "SELECT * FROM Policies WHERE policy_id = @PolicyId";
                using (var cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@PolicyId", policyId);

                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            var result = new Dictionary<string, object>();
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                result[reader.GetName(i)] = reader[i];
                            }
                            return result;
                        }
                    }
                }
            }
            return null;
        }

        public List<Dictionary<string, object>> GetSyncAuditLog(int limit = 10)
        {
            var logs = new List<Dictionary<string, object>>();

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                var query = "SELECT TOP (@Limit) * FROM PolicySyncAudit ORDER BY sync_time DESC";
                using (var cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@Limit", limit);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            var log = new Dictionary<string, object>();
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                log[reader.GetName(i)] = reader[i];
                            }
                            logs.Add(log);
                        }
                    }
                }
            }
            return logs;
        }
    }
}