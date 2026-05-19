using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using TraceNetwork.Network;


namespace TraceNetwork
{
    internal class TraceUpstreamTool : MapTool
    {
        public TraceUpstreamTool()
        {
            IsSketchTool = true;  // important: this means we respond to map clicks
            SketchType = SketchGeometryType.Point;
            SketchOutputMode = SketchOutputMode.Map;
        }

        protected override Task<bool> OnSketchCompleteAsync(Geometry geometry)
        {
            // Detect whether Ctrl is held at the time of the click so we can
            // choose between adding to or removing from the current selection.
            var ctrlPressed = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var shiftPressed = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

            SelectionCombinationMethod selectionMethod;
            try
            {
                return QueuedTask.Run(() =>
                {

                    // Ctrl + Shift = select from current selection (subset/intersect)
                    if (ctrlPressed && shiftPressed)
                    {
                        selectionMethod = SelectionCombinationMethod.And;
                    }
                    // Ctrl = remove from selection
                    else if (ctrlPressed)
                    {
                        selectionMethod = SelectionCombinationMethod.Subtract;
                    }
                    // Shift = add to selection
                    else if (shiftPressed)
                    {
                        selectionMethod = SelectionCombinationMethod.Add;
                    }
                    // No modifier = new selection
                    else
                    {
                        selectionMethod = SelectionCombinationMethod.New;
                    }
                    if (geometry is MapPoint point)
                    {
                        try
                        {
                            var nearest = NetworkService.FindNearestNode(point, 20);
                            if (nearest == null)
                            {
                                Debug.WriteLine("No nearby node found.");
                                return true;
                            }

                            var upstream = NetworkService.TraceUpstream(nearest);
                            if (upstream == null || upstream.Count == 0)
                            {
                                Debug.WriteLine("Upstream returned no nodes.");
                                return true;
                            }

                            Debug.WriteLine($"Found {upstream.Count} upstream nodes from {nearest.Id}");

                            if (Layers.msm_Node != null)
                            {
                                var nodeIds = upstream.Select(n => n.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
                                if (nodeIds.Count > 0)
                                {
                                    var whereClause = $"MUID IN ({string.Join(",", nodeIds.Select(id => $"'{id}'"))})";
                                    var filter = new QueryFilter { WhereClause = whereClause };
                                    Layers.msm_Node.Select(filter, selectionMethod);
                                }
                            }
                            else
                            {
                                Debug.WriteLine("msm_Node layer is null; cannot select nodes.");
                            }

                            // Select links where toNode is in the upstream set
                            var upstreamNodeIds = upstream.Select(n => n.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();

                            var links = NetworkService.Links ?? new System.Collections.Generic.List<Link>();
                            var matchingLinks = links
                                .Where(link => !string.IsNullOrEmpty(link?.ToId) && upstreamNodeIds.Contains(link.ToId))
                                .ToList();

                            if (matchingLinks.Count > 0)
                            {
                                if (!string.IsNullOrEmpty(NetworkService.ToNodeField))
                                {
                                    var linkClause = $"{NetworkService.ToNodeField} IN ({string.Join(",", upstreamNodeIds.Select(id => $"'{id}'"))})";
                                    var linkFilter = new QueryFilter { WhereClause = linkClause };
                                    if (Layers.msm_Link != null) Layers.msm_Link.Select(linkFilter, selectionMethod);
                                    if (Layers.msm_Weir != null) Layers.msm_Weir.Select(linkFilter, selectionMethod);
                                    if (Layers.msm_Orifice != null) Layers.msm_Orifice.Select(linkFilter, selectionMethod);
                                }
                                else
                                {
                                    Debug.WriteLine("NetworkService.ToNodeField is null or empty; skipping link selection.");
                                }
                            }
                            else
                            {
                                Debug.WriteLine("No matching links found for upstream selection.");
                            }

                            var matchingCatchments = NetworkService.Catchments
                                .Where(kvp => !string.IsNullOrEmpty(kvp.Value?.NodeId) && upstreamNodeIds.Contains(kvp.Value.NodeId));

                            var keys = matchingCatchments.Select(kvp => kvp.Value.Muid)
                                .Where(k => !string.IsNullOrEmpty(k))
                                .ToList();

                            if (keys.Count > 0 && Layers.msm_Catchment != null)
                            {
                                var catchmentClause = $"MUID IN ({string.Join(", ", keys.Select(k => $"'{k}'"))})";
                                var CatchmentFilter = new QueryFilter { WhereClause = catchmentClause };
                                try
                                {
                                    Layers.msm_Catchment.Select(CatchmentFilter, selectionMethod);
                                }
                                catch (Exception ex)
                                {
                                    FileLogger.LogException(ex, "TraceUpstreamTool: catchment select");
                                }
                            }
                            else
                            {
                                Debug.WriteLine("No matching Catchments found for upstream selection.");
                            }
                        }
                        catch (Exception ex)
                        {
                            // Log and swallow to prevent ArcGIS Pro from crashing when focus changes
                            FileLogger.LogException(ex, "TraceUpstreamTool: QueuedTask body");
                            Debug.WriteLine(ex.Message);
                        }
                    }
                    return true;
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                return Task.FromResult(true);
            }
        }

    }
}
