using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Core.Internal.Geometry;
using ArcGIS.Desktop.Catalog;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Editing;
using ArcGIS.Desktop.Extensions;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.KnowledgeGraph;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms; 

namespace TraceNetwork
{
    internal class DisplayMIKE : ArcGIS.Desktop.Framework.Contracts.Button
    {
        private string ReadEmbeddedLyrx()
        {
            var assembly = System.Reflection.Assembly.GetExecutingAssembly();

            // IMPORTANT: namespace + folder + filename
            string resourceName = "TraceNetwork.Templates.MIKE+ Project.lyrx";
            using (var stream = assembly.GetManifestResourceStream(resourceName))
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        private bool ShowDetailedOptions(out bool headLoss, out bool coverType)
        {
            headLoss = false;
            coverType = false;

            using (Form form = new Form())
            {
                form.Text = "Detailed MIKE+ Display";
                form.Width = 300;
                form.Height = 175;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.MaximizeBox = false;
                form.MinimizeBox = false;

                System.Windows.Forms.CheckBox chkHeadLoss = new System.Windows.Forms.CheckBox
                {
                    Text = "Display Manhole Head Loss",
                    Left = 15,
                    Top = 15,
                    AutoSize = true
                };

                System.Windows.Forms.CheckBox chkCoverType = new System.Windows.Forms.CheckBox
                {
                    Text = "Display Manhole Cover Type",
                    Left = 15,
                    Top = 45,
                    AutoSize = true
                };

                System.Windows.Forms.Button btnOK = new System.Windows.Forms.Button
                {
                    Text = "OK",
                    DialogResult = DialogResult.OK,
                    Width = 75,
                    Left = 110,
                    Top = 85
                };

                System.Windows.Forms.Button btnCancel = new System.Windows.Forms.Button
                {
                    Text = "Cancel",
                    DialogResult = DialogResult.Cancel,
                    Width = 75,
                    Left = 195,
                    Top = 85
                };

                form.Controls.Add(chkHeadLoss);
                form.Controls.Add(chkCoverType);
                form.Controls.Add(btnOK);
                form.Controls.Add(btnCancel);

                form.AcceptButton = btnOK;
                form.CancelButton = btnCancel;

                if (form.ShowDialog() != DialogResult.OK)
                    return false;

                headLoss = chkHeadLoss.Checked;
                coverType = chkCoverType.Checked;

                return true;
            }
        }

        protected override async void OnClick()
        {
            bool detailed = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            bool headLoss = false;
            bool coverType = false;

            if (detailed)
            {
                if (!ShowDetailedOptions(out headLoss, out coverType))
                    return;
            }

            var dialog = new OpenFileDialog
            {
                Title = "Select SQLite database(s)",
                Filter = "SQLite Database (*.sqlite)|*.sqlite|All files (*.*)|*.*",
                Multiselect = true
            };

            FileLogger.Log("OpenFileDialog initialized");

            if (dialog.ShowDialog() != DialogResult.OK)
            {
                FileLogger.Log("OpenFileDialog cancelled by user");
                return;
            }

            FileLogger.Log($"User selected {dialog.FileNames.Length} file(s)");

            var map = MapView.Active?.Map;

            if (map == null)
            {
                FileLogger.Log("MapView.Active.Map is NULL - aborting");
                return;
            }

            foreach (var muDatabase in dialog.FileNames)
            {
                FileLogger.Log($"Processing database: {muDatabase}");

                try
                {
                    string dbPath = muDatabase;
                    string content = ReadEmbeddedLyrx();
                    try {
                        //FileLogger.Log("Getting extent from SQLite...");
                        var (xmin, ymin, xmax, ymax) = GetExtentFromSQLite(dbPath);
                        //FileLogger.Log($"Extent: {xmin},{ymin},{xmax},{ymax}");
                        //FileLogger.Log("Replacing extent in lyrx...");
                        content = ReplaceExtent(content, xmin, ymin, xmax, ymax);
                    }
                    catch (Exception ex)
                    {
                        FileLogger.LogException(ex, "GetExtentFromSQLite");
                    }
                    //FileLogger.Log("Reading embedded lyrx...");

                    if (string.IsNullOrEmpty(content))
                    {
                        FileLogger.Log("ERROR: Embedded lyrx content is null/empty");
                        continue;
                    }

                    //FileLogger.Log("Replacing database in lyrx...");
                    content = ReplaceDatabase(content, dbPath);

                    //FileLogger.Log("Updating select fields...");
                    content = UpdateSelectFields(content, dbPath);
                    content = Regex.Replace(
                                content,
                                @"\s*""queryFields""\s*:\s*\[[^\]]*\],?",
                                "",
                                RegexOptions.Singleline);

                    content = ReplaceOIDField(content, dbPath);
                    
                    content = UpdateLabelExpression(content, coverType, headLoss);


                    content = Regex.Replace(
                        content,
                        @"\s*""queryFields""\s*:\s*\[[^\]]*\],?",
                        "",
                        RegexOptions.IgnoreCase | RegexOptions.Singleline);

                    string tempFile = Path.Combine(Path.GetTempPath(), "mike_project_layer_modified.lyrx");
                    //FileLogger.Log($"Writing temp lyrx: {tempFile}");

                    File.WriteAllText(tempFile, content);

                    //FileLogger.Log("Temp lyrx written successfully");

                    await QueuedTask.Run(() =>
                    {
                        //  FileLogger.Log("QueuedTask started: creating layer");

                        try
                        {
                            var layer = LayerFactory.Instance.CreateLayer(new Uri(tempFile), map);

                            if (layer == null)
                            {
                                FileLogger.Log("ERROR: LayerFactory returned NULL layer");
                                return;
                            }

                            string name = Path.GetFileNameWithoutExtension(muDatabase);
                            layer.SetName(name);

                            //  FileLogger.Log($"Layer created and named: {name}");
                        }
                        catch (Exception ex)
                        {
                            FileLogger.Log($"ERROR inside QueuedTask: {ex}");
                            throw;
                        }
                    });

                    //FileLogger.Log($"Finished processing: {muDatabase}");
                    }
                    catch (Exception ex)
                    {
                        FileLogger.Log($"FATAL ERROR processing {muDatabase}: {ex}");
                    }
            }

            //FileLogger.Log("All databases processed");
        }

        private string UpdateLabelExpression(string content, bool displayCoverType, bool displayHeadLoss)
        {
            if (displayHeadLoss)
            {
                content = content.Replace(
                    "display_headloss = False",
                    "display_headloss = True"
                );
            }
            
            if (displayCoverType)
            {
                content = content.Replace(
                    "display_covertypeno = False",
                    "display_covertypeno = True"
                );
            }

            return content;
        }

        private (double xmin, double ymin, double xmax, double ymax) GetExtentFromSQLite(string dbPath)
        {
            SQLitePCL.Batteries.Init();
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
            conn.Open();
            conn.EnableExtensions(true);
            conn.LoadExtension("mod_spatialite"); // or full path to dll

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                    SELECT 
                MIN(ST_X(geometry)) as xmin,
                MIN(ST_Y(geometry)) as ymin,
                MAX(ST_X(geometry)) as xmax,
                MAX(ST_Y(geometry)) as ymax
                    FROM msm_Node;";

            using var reader = cmd.ExecuteReader();
            reader.Read();

            return (
                reader.GetDouble(0),
                reader.GetDouble(1),
                reader.GetDouble(2),
                reader.GetDouble(3)
            );
        }

        private string ReplaceDatabase(string content, string dbPath)
        {
            string pattern = "\"workspaceConnectionString\"\\s*:\\s*\".*?DATABASE=";

            content = Regex.Replace(
                content,
                pattern + ".*?(;|\")",
                m => $"\"workspaceConnectionString\":\"DATABASE={dbPath.Replace("\\", "\\\\")}\"",
                RegexOptions.Singleline
            );

            return content;
        }

        private string ReplaceOIDField(string content, string dbPath)
        {
            using var conn = new SqliteConnection($"Data Source={dbPath}");
            conn.Open();

            bool hasObjectId =
                new SqliteCommand(
                    "SELECT 1 FROM pragma_table_info('msm_Node') WHERE name = 'OBJECTID' LIMIT 1;",
                    conn)
                .ExecuteScalar() != null;

            if (hasObjectId)
                {
                content = Regex.Replace(
                    content,
                    @"SELECT\s+muid\b",
                    "SELECT OBJECTID, muid",
                    RegexOptions.IgnoreCase
                );
                content = Regex.Replace(
                content,
                "\"oIDFields\"\\s*:\\s*\"muid\"",
                "\"oIDFields\":\"OBJECTID\""
            );
            }


            return content;
        }


        private string ReplaceExtent(string text, double xmin, double ymin, double xmax, double ymax)
    {
        return Regex.Replace(text, "\"extent\"\\s*:\\s*\\{.*?\\}",
            match =>
            {
                string block = match.Value;

                block = Regex.Replace(block, "\"xmin\"\\s*:\\s*[-+]?\\d*\\.?\\d*",
                    $"\"xmin\": {xmin.ToString(CultureInfo.InvariantCulture)}");

                block = Regex.Replace(block, "\"ymin\"\\s*:\\s*[-+]?\\d*\\.?\\d*",
                    $"\"ymin\": {ymin.ToString(CultureInfo.InvariantCulture)}");

                block = Regex.Replace(block, "\"xmax\"\\s*:\\s*[-+]?\\d*\\.?\\d*",
                    $"\"xmax\": {xmax.ToString(CultureInfo.InvariantCulture)}");

                block = Regex.Replace(block, "\"ymax\"\\s*:\\s*[-+]?\\d*\\.?\\d*",
                    $"\"ymax\": {ymax.ToString(CultureInfo.InvariantCulture)}");

                return block;
            },
            RegexOptions.Singleline);
    }

    private string UpdateSelectFields(string content, string dbPath)
        {
            var pattern = new Regex(
                @"select\s+(.+?)\s+from\s+([\w.]+)",
                RegexOptions.IgnoreCase | RegexOptions.Singleline
            );

            var result = new System.Text.StringBuilder();
            int lastIndex = 0;

            foreach (Match match in pattern.Matches(content))
            {
                // append text before match
                result.Append(content, lastIndex, match.Index - lastIndex);

                string table = match.Groups[2].Value.Split('.').Last();

                try
                {
                    var fields = GetFieldsFromSQLite(dbPath, table);

                    if (fields.Count == 0)
                    {
                        result.Append(match.Value);
                    }
                    else
                    {
                        var replacement = $"select {string.Join(", ", fields)} from {table}";
                        result.Append(replacement);
                    }
                }
                catch (Exception e)
                {
                    System.Diagnostics.Debug.WriteLine($"Skipping {table}: {e}");
                    result.Append(match.Value);
                }

                lastIndex = match.Index + match.Length;
            }

            // append remainder
            result.Append(content, lastIndex, content.Length - lastIndex);

            return result.ToString();
        }

        private List<string> GetFieldsFromSQLite(string dbPath, string tableName)
        {
            var fields = new List<string>();

            using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA table_info([{tableName}]);";

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            // Column name is in "name"
                            fields.Add(reader.GetString(reader.GetOrdinal("name")));
                        }
                    }
                }
            }

            return fields;
        }
    }
}
