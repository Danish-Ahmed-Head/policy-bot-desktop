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
        }

        public void InsertPolicy(Dictionary<string, object> policyData)
        {
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                string query = @"INSERT INTO Policies (policy_id, title, version, effective_date, description, created_at, updated_at) 
                                VALUES (@PolicyId, @Title, @Version, @EffectiveDate, @Description, @CreatedAt, @UpdatedAt)";

                using (SqlCommand cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@PolicyId", policyData["policy_id"]);
                    cmd.Parameters.AddWithValue("@Title", policyData["title"]);
                    cmd.Parameters.AddWithValue("@Version", policyData["version"]);
                    cmd.Parameters.AddWithValue("@EffectiveDate", policyData["effective_date"]);
                    cmd.Parameters.AddWithValue("@Description", policyData["description"]);
                    cmd.Parameters.AddWithValue("@CreatedAt", DateTime.Now);
                    cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.Now);

                    cmd.ExecuteNonQuery();
                }
            }
        }
    }
}