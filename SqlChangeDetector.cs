using System;
using System.Data.SqlClient;
using System.Threading.Tasks;

namespace bot
{
    public class SqlChangeDetector
    {
        private readonly string _sqlConnectionString;
        private readonly PolicySyncManager _syncManager;

        public SqlChangeDetector(string sqlConnectionString, PolicySyncManager syncManager)
        {
            _sqlConnectionString = sqlConnectionString ?? throw new ArgumentNullException(nameof(sqlConnectionString));
            _syncManager = syncManager ?? throw new ArgumentNullException(nameof(syncManager));
        }

        public async Task CheckForChangesAsync()
        {
            try
            {
                using (var sqlConnection = new SqlConnection(_sqlConnectionString))
                {
                    await sqlConnection.OpenAsync();
                    var query = @"
                SELECT md_id, CollectionName, Version, EffectiveDate, Description, PositionId
                FROM PolicyMetadata
                WHERE UpdatedAt > @LastCheck";
                    using (var command = new SqlCommand(query, sqlConnection))
                    {
                        command.Parameters.AddWithValue("@LastCheck", DateTime.UtcNow.AddMinutes(-5));
                        using (var reader = await command.ExecuteReaderAsync())
                        {
                            while (await reader.ReadAsync())
                            {
                                var mdId = reader.GetInt32(0);
                                var collectionName = reader.GetString(1);
                                var version = reader.GetString(2);
                                var effectiveDate = reader.GetDateTime(3);
                                var description = reader.GetString(4);
                                var positionId = reader.IsDBNull(5) ? (int?)null : reader.GetInt32(5);

                                await _syncManager.UpdateFirestoreFromSqlAsync(mdId, collectionName, version, effectiveDate, description, positionId);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText("sync_errors.log", $"{DateTime.Now}: CheckForChangesAsync failed: {ex.Message}\n");
                throw;
            }
        }
    }
}