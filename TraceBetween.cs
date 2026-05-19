using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using ArcGIS.Core.Data;
using ArcGIS.Core.Data.UtilityNetwork.Trace;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using Microsoft.Data.Sqlite;
using TraceNetwork.Network;


namespace TraceNetwork
{
    internal class TraceBetweenTool : MapTool
    {
        private Node _firstNode = null;
        private readonly object _stateLock = new();

        public TraceBetweenTool()
        {
            IsSketchTool = true;  // important: this means we respond to map clicks
            SketchType = SketchGeometryType.Point;
            SketchOutputMode = SketchOutputMode.Map;
        }

        protected override Task OnToolActivateAsync(bool hasMapViewChanged)
        {
            // Reset state on activation - use lock to avoid races with queued tasks
            lock (_stateLock)
            {
                _firstNode = null;
            }
            return base.OnToolActivateAsync(hasMapViewChanged);
        }


        protected override Task<bool> OnSketchCompleteAsync(Geometry geometry)
        {
            return QueuedTask.Run(() =>
            {
                if (geometry is not MapPoint point)
                    return true;

                var nearest = NetworkService.FindNearestNode(point, 20);
                if (nearest == null)
                {
                    Debug.WriteLine("No nearby node found.");
                    lock (_stateLock)
                    {
                        _firstNode = null; // Reset if second click fails
                    }
                    return true;
                }

                bool wasFirstClick = false;
                lock (_stateLock)
                {
                    if (_firstNode == null)
                    {
                        // First click — store the node
                        _firstNode = nearest;
                        wasFirstClick = true;
                    }
                }

                if (wasFirstClick)
                {
                    // First click stored; return and wait for second click
                    return true;
                }

                // Second click — perform trace
                var secondNode = nearest;
                Node firstNodeCopy;
                lock (_stateLock)
                {
                    firstNodeCopy = _firstNode;
                    _firstNode = null; // Reset for next use
                }

                Debug.WriteLine($"First node selected: {firstNodeCopy?.Id}");
                Debug.WriteLine($"Second node selected: {secondNode.Id}");

                var (nodes, links) = NetworkService.TraceBetween(firstNodeCopy, secondNode);

                try
                {
                    if (nodes != null && nodes.Count > 0 && Layers.msm_Node != null)
                    {
                        var nodeIdsList = nodes.Select(n => n.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
                        if (nodeIdsList.Count > 0)
                        {
                            var node_whereClause = $"MUID IN ({string.Join(",", nodeIdsList.Select(id => $"'{id}'"))})";
                            var node_filter = new QueryFilter { WhereClause = node_whereClause };
                            Layers.msm_Node.Select(node_filter, SelectionCombinationMethod.Add);
                        }
                    }

                    var nodeIds = nodes?.Select(n => n.Id).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (links != null && links.Count > 0 && Layers.msm_Link != null)
                    {
                        var linkIds = links.Select(l => l.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
                        if (linkIds.Count > 0)
                        {
                            var link_whereClause = $"MUID IN ({string.Join(",", linkIds.Select(id => $"'{id}'"))})";
                            var link_filter = new QueryFilter { WhereClause = link_whereClause };
                            Layers.msm_Link.Select(link_filter, SelectionCombinationMethod.Add);
                        }
                    }

                    var matchingCatchments = NetworkService.Catchments
                        .Where(kvp => !string.IsNullOrEmpty(kvp.Value?.NodeId) && nodeIds.Contains(kvp.Value.NodeId));

                    var keys = matchingCatchments.Select(kvp => kvp.Value.Muid)
                        .Where(k => !string.IsNullOrEmpty(k))
                        .ToList();

                    if (keys.Count > 0 && Layers.msm_Catchment != null)
                    {
                        var catchmentClause = $"MUID IN ({string.Join(", ", keys.Select(k => $"'{k}'"))})";
                        var CatchmentFilter = new QueryFilter { WhereClause = catchmentClause };
                        Layers.msm_Catchment.Select(CatchmentFilter, SelectionCombinationMethod.Add);
                    }
                    else
                    {
                        Debug.WriteLine("No matching Catchments found for selection.");
                    }
                }
                catch (Exception ex)
                {
                    // Log and swallow to avoid crashing when tool loses focus
                    Trace.WriteLine($"Selection error in TraceBetweenTool: {ex}");
                    FileLogger.LogException(ex, "TraceBetweenTool selection");
                }
                // Completed processing for this sketch - return true from queued task
                return true;
            });

        }

    }
}
