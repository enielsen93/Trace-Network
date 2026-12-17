using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace TraceNetwork
{
    public class OpenMikeDatabaseFolderButton : Button
    {
        protected override async void OnClick()
        {
            try
            {
                // Retrieve the database path inside a queued task because layer internals
                // must be accessed on the QueuedTask
                var dbPath = await QueuedTask.Run(() =>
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

                if (string.IsNullOrEmpty(dbPath))
                {
                    MessageBox.Show("Could not determine the MIKE database path from the selected 'msm_Node' layer.");
                    return;
                }

                var folder = Path.GetDirectoryName(dbPath);
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    MessageBox.Show($"Database folder not found: {folder}");
                    return;
                }

                // Open the folder in Explorer
                Process.Start("explorer.exe", $"\"{folder}\"");
            }
            catch (Exception ex)
            {
                FileLogger.LogException(ex, "OpenMikeDatabaseFolderButton:OnClick");
                MessageBox.Show($"Error opening MIKE database folder: {ex.Message}");
            }
        }
    }
}
