/*
Copyright(C) 2018

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program. If not, see<http://www.gnu.org/licenses/>.
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MediaBrowser.Controller;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;
using SQLitePCL.pretty;

namespace Jellyfin.Plugin.PlaybackReporting.Data
{
    public class ActivityRepository : BaseSqliteRepository, IActivityRepository
    {
        private readonly ILogger<ActivityRepository> _logger;
        protected IFileSystem FileSystem { get; private set; }

        public ActivityRepository(ILogger<ActivityRepository> logger, IServerApplicationPaths appPaths, IFileSystem fileSystem) : base(logger)
        {
            DbFilePath = Path.Combine(appPaths.DataPath, "playback_reporting.db");
            FileSystem = fileSystem;
            _logger = logger;
        }

        public void Initialize()
        {
            try
            {
                InitializeInternal();
            }

            catch (Exception ex)
            {
                Logger.LogError(ex, "Error loading PlaybackActivity database file.");
                //FileSystem.DeleteFile(DbFilePath);
                //InitializeInternal();
            }
        }

        private void InitializeInternal()
        {
            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                _logger.LogInformation("Initialize PlaybackActivity Repository");

                string sql_info = "pragma table_info('PlaybackActivity')";
                List<string> cols = new List<string>();
                foreach (var row in connection.Query(sql_info))
                {
                    string table_schema = row[1].ToString().ToLower() + ":" + row[2].ToString().ToLower();
                    cols.Add(table_schema);
                }
                string actual_schema = string.Join("|", cols);
                string required_schema = "datecreated:datetime|userid:text|itemid:text|itemtype:text|itemname:text|playbackmethod:text|clientname:text|devicename:text|playduration:int";
                if (required_schema != actual_schema)
                {
                    _logger.LogInformation("PlaybackActivity table schema miss match!");
                    _logger.LogInformation("Expected : {RequiredSchema}", required_schema);
                    _logger.LogInformation("Received : {ActualSchema}", actual_schema);
                    _logger.LogInformation("Dropping and recreating PlaybackActivity table");
                    connection.Execute("drop table if exists PlaybackActivity");
                }
                else
                {
                    _logger.LogInformation("PlaybackActivity table schema OK");
                    _logger.LogInformation("Expected : {RequiredSchema}", required_schema);
                    _logger.LogInformation("Received : {ActualSchema}", actual_schema);
                }

                // ROWID
                connection.Execute("create table if not exists PlaybackActivity (" +
                                "DateCreated DATETIME NOT NULL, " +
                                "UserId TEXT, " +
                                "ItemId TEXT, " +
                                "ItemType TEXT, " +
                                "ItemName TEXT, " +
                                "PlaybackMethod TEXT, " +
                                "ClientName TEXT, " +
                                "DeviceName TEXT, " +
                                "PlayDuration INT" +
                                ")");

                connection.Execute("create table if not exists UserList (UserId TEXT)");
            }
        }

        public string RunCustomQuery(string query_string, List<string> col_names, List<List<object>> results)
        {
            string message = "";
            bool columns_done = false;
            int change_count = 0;
            using (WriteLock.Write())
            {
                using var connection = CreateConnection(true);
                try
                {
                    using var statement = connection.PrepareStatement(query_string);
                    foreach (var row in statement.ExecuteQuery())
                    {
                        if (!columns_done)
                        {
                            foreach (var col in row.Columns())
                            {
                                col_names.Add(col.Name);
                            }
                            columns_done = true;
                        }

                        List<object> row_date = new List<object>();
                        for (int x = 0; x < row.Count; x++)
                        {
                            string cell_data = row[x].ToString();
                            row_date.Add(cell_data);
                        }
                        results.Add(row_date);

                        string type = row[0].ToString();
                    }
                    change_count = connection.GetChangeCount();
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Error in SQL");
                    message = "Error Running Query</br>" + e.Message;
                    message += "<pre>" + e + "</pre>";
                }
            }

            if(string.IsNullOrEmpty(message) && col_names.Count == 0 && results.Count == 0)
            {
                message = "Query executed, no data returned.";
                message += "</br>Number of rows effected : " + change_count;
            }

            return message;
        }

        public int RemoveUnknownUsers(List<string> known_user_ids)
        {
            string sql_query = "delete from PlaybackActivity " +
                               "where UserId not in ('" + string.Join("', '", known_user_ids) + "') ";

            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                connection.RunInTransaction(db =>
                {
                    db.Execute(sql_query);
                }, TransactionMode);
            }
            return 1;
        }

        public void ManageUserList(string action, string id)
        {
            string sql;
            if(action == "add")
            {
                sql = "insert into UserList (UserId) values (@id)";
            }
            else
            {
                sql = "delete from UserList where UserId = @id";
            }
            using (WriteLock.Write())
            {
                using var connection = CreateConnection(true);
                connection.RunInTransaction(db =>
                {
                    using var statement = db.PrepareStatement(sql);
                    statement.TryBind("@id", id);
                    statement.MoveNext();
                }, TransactionMode);
            }
        }

        public List<string> GetUserList()
        {
            List<string> user_id_list = new List<string>();
            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                string sql_query = "select UserId from UserList";
                using var statement = connection.PrepareStatement(sql_query);
                foreach (var row in statement.ExecuteQuery())
                {
                    string type = row[0].ToString();
                    user_id_list.Add(type);
                }
            }

            return user_id_list;
        }

        public List<string> GetTypeFilterList()
        {
            List<string> filter_Type_list = new List<string>();
            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                string sql_query = "select distinct ItemType from PlaybackActivity";
                using var statement = connection.PrepareStatement(sql_query);
                foreach (var row in statement.ExecuteQuery())
                {
                    string type = row[0].ToString();
                    filter_Type_list.Add(type);
                }
            }
            return filter_Type_list;
        }

        public int ImportRawData(string data)
        {
            int count = 0;
            _logger.LogInformation("Loading Data");
            using (WriteLock.Write())
            {
                using var connection = CreateConnection(true);
                StringReader sr = new StringReader(data);

                string? line = sr?.ReadLine();
                while (line != null)
                {
                    string[] tokens = line.Split('\t');
                    _logger.LogInformation("Line Length : {NumberOfTokens}", tokens.Length);
                    if (tokens.Length != 9)
                    {
                        line = sr!.ReadLine();
                        continue;
                    }

                    string date = tokens[0];
                    string user_id = tokens[1];
                    string item_id = tokens[2];
                    string item_type = tokens[3];
                    string item_name = tokens[4];
                    string play_method = tokens[5];
                    string client_name = tokens[6];
                    string device_name = tokens[7];
                    string duration = tokens[8];

                    //_logger.LogInformation(date + "\t" + user_id + "\t" + item_id + "\t" + item_type + "\t" + item_name + "\t" + play_method + "\t" + client_name + "\t" + device_name + "\t" + duration);

                    string sql = "select rowid from PlaybackActivity where DateCreated = @DateCreated and UserId = @UserId and ItemId = @ItemId";
                    using (var statement = connection.PrepareStatement(sql))
                    {

                        statement.TryBind("@DateCreated", date);
                        statement.TryBind("@UserId", user_id);
                        statement.TryBind("@ItemId", item_id);
                        bool found = false;
                        foreach (var row in statement.ExecuteQuery())
                        {
                            found = true;
                            break;
                        }

                        if (found == false)
                        {
                            _logger.LogInformation("Not Found, Adding");

                            string sql_add = "insert into PlaybackActivity " +
                                "(DateCreated, UserId, ItemId, ItemType, ItemName, PlaybackMethod, ClientName, DeviceName, PlayDuration) " +
                                "values " +
                                "(@DateCreated, @UserId, @ItemId, @ItemType, @ItemName, @PlaybackMethod, @ClientName, @DeviceName, @PlayDuration)";

                            connection.RunInTransaction(db =>
                            {
                                using var add_statment = db.PrepareStatement(sql_add);
                                add_statment.TryBind("@DateCreated", date);
                                add_statment.TryBind("@UserId", user_id);
                                add_statment.TryBind("@ItemId", item_id);
                                add_statment.TryBind("@ItemType", item_type);
                                add_statment.TryBind("@ItemName", item_name);
                                add_statment.TryBind("@PlaybackMethod", play_method);
                                add_statment.TryBind("@ClientName", client_name);
                                add_statment.TryBind("@DeviceName", device_name);
                                add_statment.TryBind("@PlayDuration", duration);
                                add_statment.MoveNext();
                            }, TransactionMode);
                            count++;
                        }
                    }

                    line = sr?.ReadLine();
                }
            }
            return count;
        }

        public string ExportRawData()
        {
            StringWriter sw = new StringWriter();

            string sql_raw = "SELECT * FROM PlaybackActivity ORDER BY DateCreated";
            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql_raw);
                foreach (var row in statement.ExecuteQuery())
                {
                    List<string> row_data = new List<string>();
                    for (int x = 0; x < row.Count; x++)
                    {
                        row_data.Add(row[x].ToString());
                    }
                    sw.WriteLine(string.Join("\t", row_data));
                }
            }
            sw.Flush();
            return sw.ToString();
        }

        public void DeleteOldData(DateTime? delBefore)
        {
            string sql = "delete from PlaybackActivity";
            if (delBefore != null)
            {
                DateTime date = (DateTime)delBefore;
                sql += " where DateCreated < '" + date.ToDateTimeParamValue() + "'";
            }

            _logger.LogInformation("DeleteOldData : {Sql}", sql);

            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                connection.RunInTransaction(db =>
                {
                    db.Execute(sql);
                }, TransactionMode);
            }
        }

        public void AddPlaybackAction(PlaybackInfo playInfo)
        {
            string sql_add = "insert into PlaybackActivity " +
                "(DateCreated, UserId, ItemId, ItemType, ItemName, PlaybackMethod, ClientName, DeviceName, PlayDuration) " +
                "values " +
                "(@DateCreated, @UserId, @ItemId, @ItemType, @ItemName, @PlaybackMethod, @ClientName, @DeviceName, @PlayDuration)";

            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                connection.RunInTransaction(db =>
                {
                    using var statement = db.PrepareStatement(sql_add);
                    statement.TryBind("@DateCreated", playInfo.Date.ToDateTimeParamValue());
                    statement.TryBind("@UserId", playInfo.UserId);
                    statement.TryBind("@ItemId", playInfo.ItemId);
                    statement.TryBind("@ItemType", playInfo.ItemType);
                    statement.TryBind("@ItemName", playInfo.ItemName);
                    statement.TryBind("@PlaybackMethod", playInfo.PlaybackMethod);
                    statement.TryBind("@ClientName", playInfo.ClientName);
                    statement.TryBind("@DeviceName", playInfo.DeviceName);
                    statement.TryBind("@PlayDuration", playInfo.PlaybackDuration);
                    statement.MoveNext();
                }, TransactionMode);
            }
        }

        public void UpdatePlaybackAction(PlaybackInfo playInfo)
        {
            string sql_add = "update PlaybackActivity set PlayDuration = @PlayDuration where DateCreated = @DateCreated and UserId = @UserId and ItemId = @ItemId";
            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                connection.RunInTransaction(db =>
                {
                    using var statement = db.PrepareStatement(sql_add);
                    statement.TryBind("@DateCreated", playInfo.Date.ToDateTimeParamValue());
                    statement.TryBind("@UserId", playInfo.UserId);
                    statement.TryBind("@ItemId", playInfo.ItemId);
                    statement.TryBind("@PlayDuration", playInfo.PlaybackDuration);
                    statement.MoveNext();
                }, TransactionMode);
            }
        }

        public bool RemovePlay(long rowId, Guid userId, Guid itemId, string recordedAt)
        {
            // SQLite can reuse a rowid after pruning. A stale card must not
            // remove a newer play, even for the same user and title.
            const string sql = """
                DELETE FROM PlaybackActivity
                WHERE rowid = ? AND UserId = ? AND ItemId = ? AND DateCreated = ?
                  AND UserId NOT IN (SELECT UserId FROM UserList)
                """;
            using (WriteLock.Write())
            {
                using var connection = CreateConnection();
                connection.Execute(sql, rowId, userId.ToString("N"), itemId.ToString("N"), recordedAt);
                return connection.Changes == 1;
            }
        }

        private static string TypeParameters(int count)
            => string.Join(",", Enumerable.Range(0, count).Select(i => $"@type{i}"));

        private static void BindTypes(IStatement statement, string[] types)
        {
            for (int i = 0; i < types.Length; i++)
            {
                statement.TryBind($"@type{i}", types[i]);
            }
        }

        public List<Dictionary<string, string>> GetUsageForUser(ReportPeriod period, string userId, string[] types)
        {
            string sql_query = "SELECT DateCreated, ItemId, ItemType, ItemName, ClientName, PlaybackMethod, DeviceName, PlayDuration, rowid " +
                               "FROM PlaybackActivity " +
                               "WHERE DateCreated >= @start_date AND DateCreated < @end_date " +
                               "AND UserId = @user_id AND UserId NOT IN (SELECT UserId FROM UserList) " +
                               "AND ItemType IN (" + TypeParameters(types.Length) + ") " +
                               "ORDER BY DateCreated";

            List<Dictionary<string, string>> items = new List<Dictionary<string, string>>();
            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql_query);
                period.BindDates(statement);
                BindTypes(statement, types);
                statement.TryBind("@user_id", userId);
                foreach (var row in statement.ExecuteQuery())
                {
                    var time = row[0].ReadDateTime();
                    Dictionary<string, string> item = new Dictionary<string, string>
                    {
                        ["RecordedAt"] = row[0].ToString(),
                        ["Time"] = period.ToReportTime(time).ToString("h:mm tt", CultureInfo.InvariantCulture),
                        ["Id"] = row[1].ToString(),
                        ["Type"] = row[2].ToString(),
                        ["ItemName"] = row[3].ToString(),
                        ["ClientName"] = row[4].ToString(),
                        ["PlaybackMethod"] = row[5].ToString(),
                        ["DeviceName"] = row[6].ToString(),
                        ["PlayDuration"] = row[7].ToString(),
                        ["RowId"] = row[8].ToString()
                    };

                    items.Add(item);
                }
            }

            return items;
        }

        public Dictionary<String, Dictionary<string, int>> GetUsageForDays(ReportPeriod period, string[] types, string? dataType)
        {
            // Group only after converting each play to the viewer's calendar day.
            string sql_query = "SELECT UserId, DateCreated, PlayDuration FROM PlaybackActivity " +
                               "WHERE DateCreated >= @start_date AND DateCreated < @end_date " +
                               "AND ItemType IN (" + TypeParameters(types.Length) + ") " +
                               "AND UserId NOT IN (SELECT UserId FROM UserList)";

            Dictionary<string, Dictionary<string, int>> usage = new Dictionary<string, Dictionary<string, int>>();

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql_query);
                period.BindDates(statement);
                BindTypes(statement, types);

                foreach (var row in statement.ExecuteQuery())
                {
                    string user_id = row[0].ToString();
                    if (!usage.TryGetValue(user_id, out var byDay))
                    {
                        byDay = new Dictionary<string, int>();
                        usage.Add(user_id, byDay);
                    }

                    string day = period.ToReportTime(row[1].ReadDateTime()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    byDay[day] = byDay.GetValueOrDefault(day) + (dataType == "count" ? 1 : row[2].ToInt());
                }
            }

            return usage;
        }

        public SortedDictionary<string, int> GetHourlyUsageReport(ReportPeriod period, string[] types)
        {
            SortedDictionary<string, int> report_data = new SortedDictionary<string, int>();
            string sql = "SELECT DateCreated, PlayDuration ";
            sql += "FROM PlaybackActivity ";
            sql += "WHERE DateCreated >= @start_date AND DateCreated < @end_date ";
            sql += "AND UserId not IN (select UserId from UserList) ";
            sql += "AND ItemType IN (" + TypeParameters(types.Length) + ")";

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);
                BindTypes(statement, types);

                foreach (var row in statement.ExecuteQuery())
                {
                    DateTime utc = row[0].ReadDateTime();
                    int duration = row[1].ToInt();

                    // Advance the instant, not the wall clock, across DST transitions.
                    while (duration > 0)
                    {
                        DateTime date = period.ToReportTime(utc);
                        int chunk = Math.Min(duration, 3600 - (date.Minute * 60 + date.Second));
                        string hour = (int)date.DayOfWeek + "-" + date.ToString("HH", CultureInfo.InvariantCulture);
                        report_data.TryGetValue(hour, out int seconds);
                        report_data[hour] = seconds + chunk;
                        duration -= chunk;
                        utc = utc.AddSeconds(chunk);
                    }
                }
            }

            return report_data;
        }

        public List<Dictionary<string, object>> GetBreakdownReport(ReportPeriod period, BreakdownColumn column)
        {
            List<Dictionary<string, object>> report = new List<Dictionary<string, object>>();

            string sql = "SELECT " + column + ", COUNT(1) AS PlayCount, SUM(PlayDuration) AS Seconds ";
            sql += "FROM PlaybackActivity ";
            sql += "WHERE DateCreated >= @start_date AND DateCreated < @end_date ";
            sql += "AND UserId not IN (select UserId from UserList) ";
            sql += "GROUP BY " + column;

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);

                foreach (var row in statement.ExecuteQuery())
                {
                    string item_label = row[0].ToString();
                    int action_count = row[1].ToInt();
                    long seconds_sum = row[2].ToInt64();

                    Dictionary<string, object> row_data = new Dictionary<string, object>
                    {
                        { "label", item_label },
                        { "count", action_count },
                        { "time", seconds_sum }
                    };
                    report.Add(row_data);
                }
            }

            return report;
        }

        public SortedDictionary<int, int> GetDurationHistogram(ReportPeriod period, string[] types)
        {
            SortedDictionary<int, int> report = new SortedDictionary<int, int>();
            string sql =
                "SELECT CAST(PlayDuration / 300 as int) AS FiveMinBlock, COUNT(1) ActionCount " +
                "FROM PlaybackActivity " +
                "WHERE DateCreated >= @start_date AND DateCreated < @end_date " +
                "AND UserId not IN (select UserId from UserList) " +
                "AND ItemType IN (" + TypeParameters(types.Length) + ") " +
                "GROUP BY CAST(PlayDuration / 300 as int) " +
                "ORDER BY CAST(PlayDuration / 300 as int) ASC";

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);
                BindTypes(statement, types);

                foreach (var row in statement.ExecuteQuery())
                {
                    int block_num = row[0].ToInt();
                    int count = row[1].ToInt();
                    report.Add(block_num, count);
                }
            }

            return report;
        }

        public List<Dictionary<string, object>> GetTvShowReport(ReportPeriod period)
        {
            List<Dictionary<string, object>> report = new List<Dictionary<string, object>>();

            string sql = "";
            sql += "SELECT substr(ItemName,0, instr(ItemName, ' - ')) AS name, ";
            sql += "COUNT(1) AS play_count, ";
            sql += "SUM(PlayDuration) AS total_duarion ";
            sql += "FROM PlaybackActivity ";
            sql += "WHERE ItemType = 'Episode' ";
            sql += "AND DateCreated >= @start_date AND DateCreated < @end_date ";
            sql += "AND UserId not IN (select UserId from UserList) ";
            sql += "GROUP BY name";

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);

                foreach (var row in statement.ExecuteQuery())
                {
                    string item_label = row[0].ToString();
                    int action_count = row[1].ToInt();
                    long seconds_sum = row[2].ToInt64();

                    Dictionary<string, object> row_data = new Dictionary<string, object>
                    {
                        { "label", item_label },
                        { "count", action_count },
                        { "time", seconds_sum }
                    };
                    report.Add(row_data);
                }
            }

            return report;
        }

        public List<Dictionary<string, object>> GetMoviesReport(ReportPeriod period)
        {
            List<Dictionary<string, object>> report = new List<Dictionary<string, object>>();

            string sql = "";
            sql += "SELECT ItemName AS name, ";
            sql += "COUNT(1) AS play_count, ";
            sql += "SUM(PlayDuration) AS total_duarion ";
            sql += "FROM PlaybackActivity ";
            sql += "WHERE ItemType = 'Movie' ";
            sql += "AND DateCreated >= @start_date AND DateCreated < @end_date ";
            sql += "AND UserId not IN (select UserId from UserList) ";
            sql += "GROUP BY name";

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);

                foreach (var row in statement.ExecuteQuery())
                {
                    string item_label = row[0].ToString();
                    int action_count = row[1].ToInt();
                    long seconds_sum = row[2].ToInt64();

                    Dictionary<string, object> row_data = new Dictionary<string, object>
                    {
                        { "label", item_label },
                        { "count", action_count },
                        { "time", seconds_sum }
                    };
                    report.Add(row_data);
                }
            }

            return report;
        }

        public List<Dictionary<string, object>> GetUserReport(ReportPeriod period)
        {
            List<Dictionary<string, object>> report = new List<Dictionary<string, object>>();

            // One row per user, even if two plays share an exact timestamp.
            const string sql = """
                SELECT DateCreated, UserId, Plays, Seconds, ItemName, DeviceName, ItemId
                FROM (
                    SELECT DateCreated, UserId, ItemName, DeviceName, ItemId,
                           COUNT(*) OVER (PARTITION BY UserId) AS Plays,
                           SUM(PlayDuration) OVER (PARTITION BY UserId) AS Seconds,
                           ROW_NUMBER() OVER (PARTITION BY UserId ORDER BY DateCreated DESC, rowid DESC) AS Rank
                    FROM PlaybackActivity
                    WHERE DateCreated >= @start_date AND DateCreated < @end_date
                      AND UserId NOT IN (SELECT UserId FROM UserList)
                )
                WHERE Rank = 1
                ORDER BY DateCreated DESC
                """;

            using (WriteLock.Read())
            {
                using var connection = CreateConnection(true);
                using var statement = connection.PrepareStatement(sql);
                period.BindDates(statement);

                foreach (var row in statement.ExecuteQuery())
                {
                    Dictionary<string, object> row_data = new Dictionary<string, object>();

                    DateTime latest_date = row[0].ReadDateTime();
                    row_data.Add("latest_date", latest_date);

                    string user_id = row[1].ToString();
                    row_data.Add("user_id", user_id);

                    int action_count = row[2].ToInt();
                    long seconds_sum = row[3].ToInt64();
                    row_data.Add("total_count", action_count);
                    row_data.Add("total_time", seconds_sum);

                    string item_name = row[4].ToString();
                    row_data.Add("item_name", item_name);

                    string client_name = row[5].ToString();
                    row_data.Add("client_name", client_name);
                    row_data.Add("item_id", row[6].ToString());

                    report.Add(row_data);
                }
            }

            return report;
        }
    }
}
