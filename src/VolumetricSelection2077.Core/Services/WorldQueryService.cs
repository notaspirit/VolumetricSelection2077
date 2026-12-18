using MessagePack;
using SharpDX;
using VolumetricSelection2077.Core.Components;
using VolumetricSelection2077.Core.Enums;
using VolumetricSelection2077.Core.Extensions;
using VolumetricSelection2077.Core.Models;
using Result = SharpDX.Result;
using WEnums = WolvenKit.RED4.Types.Enums;
using ResourcePath = WolvenKit.RED4.Types.ResourcePath;

namespace VolumetricSelection2077.Core.Services;

/// <summary>
/// Selects world nodes that intersect a query volume and produces the corresponding AXL removal data.
/// </summary>
/// <remarks>
/// Sectors and nodes are queried in parallel. Depending on the node type, intersection is determined by
/// mesh collision checks, PhysX collision shapes, or node transform positions.
/// </remarks>
public class WorldQueryService : IWorldQueryService
{
    private const string SectorBoundsFiltering = "SectorBoundsFiltering";
    private const string SectorQuerying = "SectorQuerying";
    
    /// <summary>
    /// Node types whose mesh instances are reported as actor deletions.
    /// </summary>
    private static readonly string[] InstancedMeshNodes = [
        "worldInstancedMeshNode",
        "worldInstancedDestructibleMeshNode",
        "worldFoliageNode"
    ];
    
    private readonly ICacheService _cacheService;
    private readonly IGameFileService _gameFileService;
    
    /// <summary>
    /// Initializes a new instance of the <see cref="WorldQueryService"/> class.
    /// </summary>
    /// <param name="cacheService">Cache service used to enumerate and listen for sector bounds.</param>
    /// <param name="gameFileService">Game file service used to load sectors, meshes, and PhysX collision meshes.</param>
    public WorldQueryService(ICacheService cacheService,
        IGameFileService gameFileService)
    {
        _cacheService = cacheService;
        _gameFileService = gameFileService;
    }
    
    /// <summary>
    /// Queries all cached sectors that intersect the query volume and builds a complete AXL removal file.
    /// </summary>
    /// <param name="query">The selection query containing the bounds, data source, and node filters.</param>
    /// <param name="progressService">The <see cref="IProgressService"/> this operation will report to.
    /// It is assumed that this operation is the only one reporting to this instance.</param>
    /// <param name="verbose">Returns messages in the result about common issues found in vanilla sectors if true</param>
    /// <returns>
    /// A result containing the removal file. The status is <see cref="ResultStatus.Warning"/> when one or
    /// more sectors fail or produce warnings; <c>Data</c> is only set when at least one sector has deletions.
    /// </returns>
    public async Task<Result<AxlRemovalFile>> QueryWorldData(VSQuery query, IProgressService? progressService = null, bool verbose = false)
    {
        var result = new Result<AxlRemovalFile>
        {
            Status = ResultStatus.Ok
        };
        
        progressService?.AddSection(new ProgressSection(SectorBoundsFiltering, 1, true));
        progressService?.AddSection(new ProgressSection(SectorQuerying, 8, true));
        progressService?.AddTarget(SectorBoundsFiltering, 1);
        var startListeningResult = _cacheService.StartListening();
        if (startListeningResult.Status == ResultStatus.Error)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage(startListeningResult.Message);
            return result;
        }
        
        var sectorSources = new List<(CacheDatabase Database, bool Verbose)>();
        if (query.DataSource.VanillaEnabled())
            sectorSources.Add((CacheDatabase.VanillaBounds, verbose));
        if (query.DataSource.ModdedEnabled())
            sectorSources.Add((CacheDatabase.ModdedBounds, true));

        var sectors = new List<(ResourcePath Path, bool Verbose)>();
        var cacheErrors = new List<string>();
        foreach (var source in sectorSources)
        {
            var cachedEntriesResult = _cacheService.GetAllEntries(source.Database);
            if (cachedEntriesResult.Status == ResultStatus.Error || cachedEntriesResult.Data == null)
            {
                cacheErrors.Add(cachedEntriesResult.Message);
                continue;
            }

            sectors.AddRange(cachedEntriesResult.Data
                .Where(s => SectorInfoMatchesFilters(
                    MessagePackSerializer.Deserialize<VSSectorInfo>(s.Value), s.Key, query))
                .Select(s => (Path: s.Key, source.Verbose)));
        }

        if (cacheErrors.Count > 0)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Failed to get cached sector info: {string.Join("\n", cacheErrors)}");
            _cacheService.StopListening();
            return result;
        }

        progressService?.AddTarget(SectorQuerying, (uint)sectors.Count);
        progressService?.AddProgress(SectorBoundsFiltering, 1);

        var sectorTasks = sectors.Select(sector => Task.Run(async () =>
        {
            var sectorResult = await QuerySector(sector.Path, query, sector.Verbose);
            progressService?.AddProgress(SectorQuerying, 1);
            return sectorResult;
        })).ToArray();

        await Task.WhenAll(sectorTasks);

        var removalFile = new AxlRemovalFile
        {
            Streaming = new AxlRemovalStreaming
            {
                Sectors = []
            }
        };

        for (var i = 0; i < sectorTasks.Length; i++)
        {
            var sectorResult = sectorTasks[i].Result;
            switch (sectorResult.Status)
            {
                case ResultStatus.Error:
                    result.Status = ResultStatus.Warning;
                    result.AddMessage($"Failed to query sector with path {sectors[i].Path}: {sectorResult.Message}");
                    break;
                case ResultStatus.Warning:
                    result.Status = ResultStatus.Warning;
                    result.AddMessage($"Warning when querying sector with path {sectors[i].Path}: {sectorResult.Message}");
                    break;
                case ResultStatus.Ok:
                default:
                    break;
            }

            if (sectorResult.Data != null)
                removalFile.Streaming.Sectors.Add(sectorResult.Data);
        }
        
        if (removalFile.Streaming.Sectors.Count > 0)
            result.Data = removalFile;
        
        var stopListeningResult = _cacheService.StopListening();
        if (stopListeningResult.Status == ResultStatus.Error)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage(stopListeningResult.Message);
        }
        
        return result;
    }

    /// <summary>
    /// Queries a single streaming sector and builds the AXL removal data for its matching nodes.
    /// </summary>
    /// <param name="sectorPath">Path of the sector resource to query.</param>
    /// <param name="query">The selection query containing the bounds and node filters.</param>
    /// <param name="verbose">Returns messages in the result about common issues found in vanilla sectors if true</param>
    /// <returns>
    /// A result containing the sector removal data. The status is <see cref="ResultStatus.Error"/> if the
    /// sector cannot be loaded, <see cref="ResultStatus.Warning"/> if any node query fails or warns, and
    /// <c>Data</c> is only set when at least one node is deleted.
    /// </returns>
    public async Task<Result<AxlRemovalSector>> QuerySector(ResourcePath sectorPath, VSQuery query, bool verbose = false)
    {
        var result = new Result<AxlRemovalSector>
        {
            Status = ResultStatus.Ok
        };

        var sectorResult = _gameFileService.GetResource<VSSector>(sectorPath);
        if (sectorResult.Status == ResultStatus.Error || sectorResult.Data == null)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Failed to get sector {sectorPath}: {sectorResult.Message}");
            return result;
        }

        var removalSector = new AxlRemovalSector
        {
            ExpectedNodes = sectorResult.Data.NodeData.Length,
            Path = sectorPath.GetResolvedText() ?? sectorPath.ToString(),
            NodeDeletions = []
        };

        var nodeResults =
            sectorResult.Data.NodeData.Select((nodeData, i) => Task.Run(() => QueryNode(nodeData, sectorResult.Data.Nodes[nodeData.NodeIndex], i, query))).ToArray();
        await Task.WhenAll(nodeResults);

        var i = 0;
        foreach (var nodeResult in nodeResults)
        {
            switch (nodeResult.Result.Status)
            {
                case ResultStatus.Error:
                    if (!verbose && nodeResult.Result.Message.Contains("Failed to get CR2W file at specified filepath"))
                        break;
                    result.Status = ResultStatus.Warning;
                    result.AddMessage($"Failed to query node at index {i}: {nodeResult.Result.Message}");
                    break;
                case ResultStatus.Warning:
                    if (!verbose && nodeResult.Result.Message.Contains("Failed to get CR2W file at specified filepath"))
                        break;
                    result.Status = ResultStatus.Warning;
                    result.AddMessage($"Warning when querying node at index {i}: {nodeResult.Result.Message}");
                    break;
                case ResultStatus.Ok:
                default:
                    break;
            }

            if (nodeResult.Result.Data != null)
                removalSector.NodeDeletions.Add(nodeResult.Result.Data);
            
            i++;
        }
        
        if (removalSector.NodeDeletions.Count > 0)
            result.Data = removalSector;
        
        return result;
    }

    /// <summary>
    /// Queries a single node and determines whether it should be removed.
    /// </summary>
    /// <param name="nodeData">Transform and bounds data for the node.</param>
    /// <param name="node">Node metadata such as type, resource path, and collision actors.</param>
    /// <param name="nodeDataIndex">Index of the node data entry within the sector.</param>
    /// <param name="query">The selection query containing the bounds and node filters.</param>
    /// <returns>
    /// A result whose <c>Data</c> is set when the node should be removed. The result is empty when the node
    /// is filtered out or does not intersect the query volume.
    /// </returns>
    /// <remarks>
    /// Dispatches to the mesh, collision actor, or transform based query depending on the node.
    /// </remarks>
    private async Task<Result<AxlRemovalNodeDeletion>> QueryNode(VSNodeData nodeData,
        IVSNode node,
        int nodeDataIndex,
        VSQuery query)
    {
        if (!NodeMatchesFilters(nodeData, node, nodeDataIndex, query))
            return new Result<AxlRemovalNodeDeletion> { Status = ResultStatus.Ok };

        if (!query.ApplySpatialFiltering)
            return new Result<AxlRemovalNodeDeletion>
            {
                Status = ResultStatus.Ok,
                Data = new AxlRemovalNodeDeletion
                {
                    Index = nodeDataIndex,
                    Type = node.Type
                }
            };

        object resolvedNode;

        var result = new Result<AxlRemovalNodeDeletion>();
        
        if (node is VSCookedNode cookedNode)
        {
            if (nodeData.InnerNodeIndex < cookedNode.InnerNodes.Length)
                resolvedNode = cookedNode.InnerNodes[nodeData.InnerNodeIndex];
            else
            {
                resolvedNode = node;
                result.Status = ResultStatus.Warning;
                result.AddMessage($"Nodedata at index {nodeDataIndex} inner node index {nodeData.InnerNodeIndex} is out of range. Using root node only.");
            }
        }
        else
        {
            resolvedNode = node;
        }

        var queryResult = resolvedNode switch
        {
            IVSResourceNode resourceNode when IsMeshNode(resourceNode) => QueryMeshNode(nodeData, resourceNode, node.Type,
                nodeDataIndex, query),
            IVSCollisionNode collisionNode => await QueryActorNode(collisionNode, node.Type, nodeDataIndex, query),
            _ => QueryTransformNode(nodeData, node, nodeDataIndex, query)
        };

        result.Status = result.Status > queryResult.Status ? result.Status : queryResult.Status;
        result.AddMessage(queryResult.Message);
        result.Data = queryResult.Data;
        
        return result;
    }

    /// <summary>
    /// Determines whether a node references a mesh resource.
    /// </summary>
    /// <param name="node">Node metadata to inspect.</param>
    /// <returns>
    /// <c>true</c> if the resource path ends with <c>.mesh</c> or <c>.w2mesh</c>; otherwise <c>false</c>.
    /// </returns>
    private static bool IsMeshNode(IVSResourceNode node)
    {
        var path = node.ResourcePath.GetResolvedText() ?? string.Empty;
        return path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".w2mesh", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Queries a mesh node by testing its mesh instances against the selection volume.
    /// </summary>
    /// <param name="nodeData">Transform and bounds data for the node.</param>
    /// <param name="node">Node metadata containing the mesh resource path and type.</param>
    /// <param name="type">Real node type</param>
    /// <param name="nodeDataIndex">Index of the node data entry within the sector.</param>
    /// <param name="query">The selection query containing the bounds.</param>
    /// <returns>
    /// A result whose <c>Data</c> contains the node deletion when any mesh instance intersects the query.
    /// The result is empty when the node's bounds or instances do not intersect the query volume.
    /// </returns>
    /// <remarks>
    /// Returns a <see cref="ResultStatus.Error"/> result when the mesh resource cannot be loaded.
    /// </remarks>
    private Result<AxlRemovalNodeDeletion> QueryMeshNode(VSNodeData nodeData,
        IVSResourceNode node,
        string type,
        int nodeDataIndex,
        VSQuery query)
    {
        var result = new Result<AxlRemovalNodeDeletion>
        {
            Status = ResultStatus.Ok
        };

        if (nodeData.AABB != null)
        {
            var nodeDataAABB = (BoundingBox)nodeData.AABB;
            if (query.OBB.Contains(ref nodeDataAABB) == ContainmentType.Disjoint)
                return result;
        }

        var meshResult = _gameFileService.GetResource<VSMesh>(node.ResourcePath!);
        if (meshResult.Status == ResultStatus.Error || meshResult.Data == null)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Failed to get mesh {node.ResourcePath}: {meshResult.Message}");
            return result;
        }

        var matchingInstances = CollisionCheckService.IsMeshInsideBox(meshResult.Data,
            query.OBB,
            query.AABB,
            nodeData.Transforms);

        if (matchingInstances.Count == 0)
            return result;

        result.Data = new AxlRemovalNodeDeletion
        {
            Type = type,
            Index = nodeDataIndex
        };

        if (InstancedMeshNodes.Contains(type))
        {
            result.Data.ActorDeletions = matchingInstances;
            result.Data.ExpectedActors = nodeData.Transforms.Length;
        }

        return result;
    }

    /// <summary>
    /// Queries a collision node by testing each actor's collision shapes against the selection volume.
    /// </summary>
    /// <param name="node">Node metadata containing the collision actors and sector hash.</param>
    /// <param name="nodeDataIndex">Index of the node data entry within the sector.</param>
    /// <param name="type">Real node type</param>
    /// <param name="query">The selection query containing the bounds.</param>
    /// <returns>
    /// A result whose <c>Data</c> contains the node deletion with the matching actor indices. The result is
    /// empty when no actor intersects the query volume.
    /// </returns>
    /// <remarks>
    /// Warnings from individual actors are aggregated into the result message, and the result status is
    /// <see cref="ResultStatus.Warning"/> when any actor reports one.
    /// </remarks>
    private async Task<Result<AxlRemovalNodeDeletion>> QueryActorNode(IVSCollisionNode node,
        string type,
        int nodeDataIndex,
        VSQuery query)
    {
        var result = new Result<AxlRemovalNodeDeletion>
        {
            Status = ResultStatus.Ok
        };

        List<int> actorRemovals = [];
        var actorIndex = 0;

        foreach (var actor in node.Actors)
        {
            var actorResult = await ShouldRemoveActor(node, actor, actorIndex, nodeDataIndex, query);

            if (actorResult.Status == ResultStatus.Warning)
            {
                result.Status = ResultStatus.Warning;
                result.AddMessage(actorResult.Message);
            }

            if (actorResult.Data)
                actorRemovals.Add(actorIndex);

            actorIndex++;
        }

        if (actorRemovals.Count == 0)
            return result;

        result.Data = new AxlRemovalNodeDeletion
        {
            Index = nodeDataIndex,
            Type = type,
            ActorDeletions = actorRemovals,
            ExpectedActors = node.Actors.Length
        };
        return result;
    }

    /// <summary>
    /// Determines whether a collision actor intersects the selection volume.
    /// </summary>
    /// <param name="node">Node that owns the actor; its sector hash is used to load PhysX meshes.</param>
    /// <param name="actor">Collision actor to test.</param>
    /// <param name="actorIndex">Index of the actor within the node, used in warning messages.</param>
    /// <param name="nodeDataIndex">Index of the node data entry, used in warning messages.</param>
    /// <param name="query">The selection query containing the bounds.</param>
    /// <returns>
    /// A result whose <c>Data</c> is <c>true</c> when any shape intersects the selection volume, otherwise
    /// <c>false</c>. Failed collision mesh loads produce a <see cref="ResultStatus.Warning"/> with the
    /// details in the message.
    /// </returns>
    private async Task<Result<bool>> ShouldRemoveActor(IVSCollisionNode node,
        VSCollisionActor actor,
        int actorIndex,
        int nodeDataIndex,
        VSQuery query)
    {
        var result = new Result<bool>
        {
            Status = ResultStatus.Ok,
            Data = false
        };

        var shapeIndex = 0;
        foreach (var shape in actor.Shapes)
        {
            switch (shape)
            {
                case VSCollisionMeshShape meshShape:
                    var collisionMeshResult = await _gameFileService.GetPhysXMesh(node.SectorHash, meshShape.Hash);
                    if (collisionMeshResult.Status == ResultStatus.Error || collisionMeshResult.Data == null)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"Failed to get collision mesh for actor {actorIndex} shape index {shapeIndex} in node {nodeDataIndex}: {collisionMeshResult.Message}");
                        break;
                    }

                    if (CollisionCheckService.IsCollisionMeshInsideSelectionBox(collisionMeshResult.Data, query.OBB, query.AABB, actor.Transform, shape.Transform))
                    {
                        result.Data = true;
                        return result;
                    }
                    break;
                case VSCollisionBoxShape collisionBoxShape:
                    if (CollisionCheckService.IsCollisionBoxInsideSelectionBox(collisionBoxShape, actor.Transform, query.AABB, query.OBB))
                    {
                        result.Data = true;
                        return result;
                    }
                    break;
                case VSCollisionCapsuleShape collisionCapsuleShape:
                    if (CollisionCheckService.IsCollisionCapsuleInsideSelectionBox(collisionCapsuleShape, actor.Transform, query.AABB, query.OBB))
                    {
                        result.Data = true;
                        return result;
                    }
                    break;
                case VSCollisionSphereShape collisionSphereShape:
                    if (CollisionCheckService.IsCollisionSphereInsideSelectionBox(collisionSphereShape, actor.Transform, query.OBB))
                    {
                        result.Data = true;
                        return result;
                    }
                    break;
            }
            shapeIndex++;
        }

        return result;
    }

    /// <summary>
    /// Queries a node without mesh or collision data by testing its transforms against the selection volume.
    /// </summary>
    /// <param name="nodeData">Transform data for the node.</param>
    /// <param name="node">Node metadata containing the node type.</param>
    /// <param name="nodeDataIndex">Index of the node data entry within the sector.</param>
    /// <param name="query">The selection query containing the bounds.</param>
    /// <returns>
    /// A result whose <c>Data</c> contains the node deletion when any transform position is inside the query
    /// volume; otherwise the result is empty.
    /// </returns>
    private static Result<AxlRemovalNodeDeletion> QueryTransformNode(VSNodeData nodeData,
        IVSNode node,
        int nodeDataIndex,
        VSQuery query)
    {
        var result = new Result<AxlRemovalNodeDeletion>
        {
            Status = ResultStatus.Ok
        };

        foreach (var transform in nodeData.Transforms)
        {
            if (query.OBB.Contains(transform.Position) == ContainmentType.Disjoint)
                continue;

            result.Data = new AxlRemovalNodeDeletion
            {
                Index = nodeDataIndex,
                Type = node.Type
            };
            return result;
        }

        return result;
    }
    
    /// <summary>
    /// Determines whether a node passes the query's node filters.
    /// </summary>
    /// <param name="nodeData">Transform and bounds data for the node.</param>
    /// <param name="node">Node metadata to evaluate.</param>
    /// <param name="nodeDataIndex">Index of the node data entry within the sector.</param>
    /// <param name="query">The selection query containing the filters.</param>
    /// <returns>
    /// <c>true</c> when no filters are configured, when all required filters pass and there are no
    /// non-required filters, or when all required filters pass and at least one non-required filter
    /// matches; otherwise <c>false</c>.
    /// </returns>
    private static bool NodeMatchesFilters(VSNodeData nodeData, IVSNode node, int nodeDataIndex, VSQuery query)
    {
        if (query.NodeFilters.Count == 0)
            return true;
        
        if (query.NodeFilters.Where(f => f.Required).Any(f => !f.Filter(nodeData, node, nodeDataIndex)))
            return false;

        var optionalFilters = query.NodeFilters.Where(f => !f.Required).ToArray();
        return optionalFilters.Length == 0 ||
               optionalFilters.Any(f => f.Filter(nodeData, node, nodeDataIndex));
    }
    
    /// <summary>
    /// Determines whether a sector info passes the query's sector info filters.
    /// </summary>
    /// <param name="sectorInfo">Cached SectorInfo</param>
    /// <param name="name">Path of the sector</param>
    /// <param name="query">The selection query containing the filters.</param>
    /// <returns>
    /// <c>true</c> when no filters are configured, when all required filters pass and there are no
    /// non-required filters, or when all required filters pass and at least one non-required filter
    /// matches; otherwise <c>false</c>.
    /// </returns>
    private static bool SectorInfoMatchesFilters(VSSectorInfo sectorInfo, ResourcePath name, VSQuery query)
    {
        if (query.SectorInfoFilters.Count == 0)
            return true;
        
        if (query.SectorInfoFilters.Where(f => f.Required).Any(f => !f.Filter(sectorInfo, name)))
            return false;

        var optionalFilters = query.SectorInfoFilters.Where(f => !f.Required).ToArray();
        return optionalFilters.Length == 0 ||
               optionalFilters.Any(f => f.Filter(sectorInfo, name));
    }
    
    
}
