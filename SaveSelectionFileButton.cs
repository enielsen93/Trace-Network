using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGIS.Core.Data;
using Microsoft.Win32;

namespace TraceNetwork
{
    public class SaveSelectionFileButton : Button
    {
        protected override async void OnClick()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "MIKE Selection files (*.mus)|*.mus|All files (*.*)|*.*",
                DefaultExt = ".mus",
                AddExtension = true
            };

            bool? result = dlg.ShowDialog();
            if (result != true) return;

            try
            {
                // Gather selections on queued task
                var blocks = await QueuedTask.Run(() =>
                {
                    var map = new List<(string Table, List<string> Muids)>();

                    void AddBlock(string name, FeatureLayer layer)
                    {
                        if (layer == null) return;
                        var sel = layer.GetSelection();
                        var oids = sel.GetObjectIDs();
                        if (oids == null || oids.Count == 0) return;

                        var muids = new List<string>();
                        var table = layer.GetTable();
                        if (table == null) return;

                        using (var rowCursor = table.Search())
                        {
                            while (rowCursor.MoveNext())
                            {
                                using (var row = rowCursor.Current)
                                {
                                    if (oids.Contains(row.GetObjectID()))
                                    {
                                        var muidObj = row["muid"];
                                        if (muidObj != null && muidObj != DBNull.Value)
                                            muids.Add(muidObj.ToString());
                                    }
                                }
                            }
                        }

                        if (muids.Count > 0)
                            map.Add((name, muids));
                    }

                    AddBlock("msm_Node", Layers.msm_Node);
                    AddBlock("msm_Link", Layers.msm_Link);
                    AddBlock("msm_Weir", Layers.msm_Weir);
                    AddBlock("msm_Catchment", Layers.msm_Catchment);
                    AddBlock("msm_Orifice", Layers.msm_Orifice);

                    return map;
                });

                var sb = new StringBuilder();
                for (int i = 0; i < blocks.Count; i++)
                {
                    var b = blocks[i];
                    sb.AppendLine(b.Table);
                    foreach (var muid in b.Muids)
                        sb.AppendLine(muid);

                    if (i != blocks.Count - 1)
                        sb.AppendLine(); // blank line between blocks
                }

                File.WriteAllText(dlg.FileName, sb.ToString());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to save file: {ex.Message}");
            }
        }
    }
}
