using ArcGIS.Core.Data;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using TraceNetwork.Network;

namespace TraceNetwork
{
    internal class OpenSelectionFileButton : ArcGIS.Desktop.Framework.Contracts.Button
    {
        private const string BrowseOption = "Browse for selection file(s)...";

        protected override async void OnClick()
        {
            try
            {
                var databasePath = await QueuedTask.Run(() =>
                {
                    var layer = Layers.msm_Node;
                    if (layer == null)
                        return null;

                    var dataConn = layer.GetDataConnection();
                    if (dataConn == null)
                        return null;

                    var prop = dataConn.GetType().GetProperty("WorkspaceConnectionString");
                    if (prop == null)
                        return null;

                    var conString = prop.GetValue(dataConn) as string;
                    if (string.IsNullOrEmpty(conString))
                        return null;

                    var parts = conString
                        .Split(';')
                        .Select(p => p.Split(new[] { '=' }, 2))
                        .Where(p => p.Length == 2 && p[0].Equals("DATABASE", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (parts.Count == 0)
                        return null;

                    return parts[0][1];
                });

                if (!File.Exists(databasePath))
                {
                    MessageBox.Show(
                        $"MIKE+ database not found:\n{databasePath}",
                        "Selection",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                List<string> selectionIds = GetSelectionIds(databasePath);

                string selectedOption = ShowSelectionDialog(selectionIds);

                if (string.IsNullOrWhiteSpace(selectedOption))
                    return;

                if (selectedOption == BrowseOption)
                {
                    OpenSelectionFiles();
                    return;
                }

                QueuedTask.Run(() =>
                {
                    ClearSelections();
                    ApplyDatabaseSelection(databasePath, selectedOption);
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "Selection error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        // ------------------------------------------------------------
        // Configure the MIKE+ database path
        // ------------------------------------------------------------

        private static string GetDatabasePath()
        {

            string databasePath = NetworkService.SqlitePath;

            if (string.IsNullOrWhiteSpace(databasePath))
                throw new InvalidOperationException(
                    "The MIKE+ database path has not been initialized.");

            return databasePath;
        }

        // ------------------------------------------------------------
        // Read unique selection IDs from the database
        // ------------------------------------------------------------

        private static List<string> GetSelectionIds(string databasePath)
        {
            var selectionIds = new List<string>();

            using var connection = new SqliteConnection(
                $"Data Source={databasePath};Mode=ReadOnly");

            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT DISTINCT selectionid
                FROM m_Selection
                WHERE active = 1
                  AND selectionid IS NOT NULL
                  AND TRIM(selectionid) <> ''
                ORDER BY selectionid;";

            using var reader = command.ExecuteReader();

            while (reader.Read())
                selectionIds.Add(reader.GetString(0));

            return selectionIds;
        }

        // ------------------------------------------------------------
        // Show one dialog for database selections or .mus files
        // ------------------------------------------------------------

        private static string ShowSelectionDialog(
            List<string> selectionIds)
        {
            string selectedOption = null;

            var window = new Window
            {
                Title = "Open selection",
                Width = 430,
                Height = 420,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize,
                ShowInTaskbar = false,
                SizeToContent = SizeToContent.Manual
            };

            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            panel.Children.Add(new TextBlock
            {
                Text = "Select a database selection or browse for selection files:",
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap
            });

            var listBox = new ListBox
            {
                MinHeight = 250,
                MaxHeight = 300
            };

            listBox.Items.Add(BrowseOption);

            foreach (string selectionId in selectionIds)
                listBox.Items.Add(selectionId);

            listBox.SelectedIndex = 0;

            panel.Children.Add(listBox);

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };

            var openButton = new System.Windows.Controls.Button
            {
                Content = "Open",
                Width = 80,
                Margin = new Thickness(0, 0, 8, 0),
                IsDefault = true
            };

            void OpenSelectedOption()
            {
                selectedOption = listBox.SelectedItem?.ToString();
                window.DialogResult = true;
                window.Close();
            }

            openButton.Click += (_, _) => OpenSelectedOption();

            listBox.MouseDoubleClick += (_, _) =>
            {
                if (listBox.SelectedItem != null)
                    OpenSelectedOption();
            };

            var cancelButton = new System.Windows.Controls.Button
            {
                Content = "Cancel",
                Width = 80,
                IsCancel = true
            };

            buttonPanel.Children.Add(openButton);
            buttonPanel.Children.Add(cancelButton);
            panel.Children.Add(buttonPanel);

            window.Content = panel;
            window.ShowDialog();

            return selectedOption;
        }

        // ------------------------------------------------------------
        // Database selection
        // ------------------------------------------------------------

        private static void ApplyDatabaseSelection(
            string databasePath,
            string selectionId)
        {
            var selections = new Dictionary<string, List<string>>(
                StringComparer.OrdinalIgnoreCase);

            using (var connection = new SqliteConnection(
                $"Data Source={databasePath};Mode=ReadOnly"))
            {
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    SELECT tablename, itemmuid
                    FROM m_Selection
                    WHERE selectionid = $selectionId
                      AND active = 1
                      AND tablename IS NOT NULL
                      AND itemmuid IS NOT NULL;";

                command.Parameters.AddWithValue(
                    "$selectionId", selectionId);

                using var reader = command.ExecuteReader();

                while (reader.Read())
                {
                    string tableName = reader.GetString(0);
                    string itemMuid = reader.GetString(1);

                    if (!selections.TryGetValue(tableName, out var muids))
                    {
                        muids = new List<string>();
                        selections[tableName] = muids;
                    }

                    muids.Add(itemMuid);
                }
            }

            var layerMap = GetLayerMap();

            foreach (var entry in selections)
            {
                if (!layerMap.TryGetValue(entry.Key, out var layer))
                    continue;

                SelectMuids(
                    layer,
                    entry.Value,
                    SelectionCombinationMethod.Add);
            }
        }

        // ------------------------------------------------------------
        // Open and apply one or more .mus files
        // ------------------------------------------------------------

        private static void OpenSelectionFiles()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open selection file(s)",
                Filter = "MIKE+ selection files (*.mus)|*.mus|All files (*.*)|*.*",
                Multiselect = true
            };

            if (dialog.ShowDialog() != true)
                return;

            QueuedTask.Run(() =>
            {
                ClearSelections();

                foreach (string filePath in dialog.FileNames)
                    ApplyMusFile(filePath);
            });
        }

        private static void ApplyMusFile(string filePath)
        {
            string content = File.ReadAllText(filePath);

            // Each block starts with a table name, followed by MUIDs.
            // Blocks are separated by blank lines.
            string[] blocks = content.Split(
                new[] { "\r\n\r\n", "\n\n", "\r\r" },
                StringSplitOptions.RemoveEmptyEntries);

            var layerMap = GetLayerMap();

            foreach (string block in blocks)
            {
                string[] lines = block
                    .Split(new[] { '\r', '\n' },
                        StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim())
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .ToArray();

                if (lines.Length < 2)
                    continue;

                string tableName = lines[0];

                if (!layerMap.TryGetValue(tableName, out var layer))
                    continue;

                List<string> muids = lines
                    .Skip(1)
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .ToList();

                SelectMuids(
                    layer,
                    muids,
                    SelectionCombinationMethod.Add);
            }
        }

        // ------------------------------------------------------------
        // Layer mapping
        // ------------------------------------------------------------

        private static Dictionary<string, FeatureLayer> GetLayerMap()
        {
            return new Dictionary<string, FeatureLayer>(
                StringComparer.OrdinalIgnoreCase)
            {
                { "msm_Node", Layers.msm_Node },
                { "msm_Link", Layers.msm_Link },
                { "msm_Weir", Layers.msm_Weir },
                { "msm_Catchment", Layers.msm_Catchment },
                { "msm_Orifice", Layers.msm_Orifice }
            };
        }

        // ------------------------------------------------------------
        // Clear current selections on the supported layers
        // ------------------------------------------------------------

        private static void ClearSelections()
        {
            foreach (var layer in GetLayerMap().Values)
            {
                if (layer == null)
                    continue;

                layer.Select(
                    new QueryFilter { WhereClause = "1=0" },
                    SelectionCombinationMethod.New);
            }
        }

        // ------------------------------------------------------------
        // Select features by MUID
        // ------------------------------------------------------------

        private static void SelectMuids(
            FeatureLayer layer,
            List<string> muids,
            SelectionCombinationMethod combinationMethod)
        {
            if (layer == null || muids == null || muids.Count == 0)
                return;

            const int batchSize = 500;

            foreach (var batch in muids.Distinct().Chunk(batchSize))
            {
                string values = string.Join(
                    ",",
                    batch.Select(muid =>
                        $"'{muid.Replace("'", "''")}'"));

                var queryFilter = new QueryFilter
                {
                    WhereClause = $"muid IN ({values})"
                };

                layer.Select(queryFilter, combinationMethod);
            }
        }
    }
}