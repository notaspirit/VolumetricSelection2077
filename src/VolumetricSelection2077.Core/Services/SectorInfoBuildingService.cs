using System.Collections.Concurrent;
using MessagePack;
using SharpDX;
using VolumetricSelection2077.Core.Components;
using VolumetricSelection2077.Core.Enums;
using VolumetricSelection2077.Core.Models;
using WolvenKit.Common;
using WEnums = WolvenKit.RED4.Types.Enums;
using Vector3 = SharpDX.Vector3;
using Result = VolumetricSelection2077.Core.Models.Result;
using ResourcePath = WolvenKit.RED4.Types.ResourcePath;

namespace VolumetricSelection2077.Core.Services;

/// <summary>
/// Builds accurate bounding boxes for streaming sectors and writes them to the sector bounds cache.
/// </summary>
public class SectorInfoBuildingService : ISectorInfoBuildingService
{
    private const string StartupProgressSection = "BoundingBoxBuilderStartup";
    private const string ProcessingProgressSection = "BoundingBoxBuilderProcessing";

    private readonly ICacheService _cacheService;
    private readonly IGameFileService _gameFileService;
    private readonly IArchiveManager _archiveManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="SectorInfoBuildingService"/> class.
    /// </summary>
    /// <param name="cacheService">Cache service used to enumerate and write sector bounds.</param>
    /// <param name="gameFileService">Game file service used to load sectors, meshes, and PhysX collision meshes.</param>
    /// <param name="archiveManager">Archive manager used for indexing game files</param>
    public SectorInfoBuildingService(
        ICacheService cacheService,
        IGameFileService gameFileService,
        IArchiveManager archiveManager)
    {
        _cacheService = cacheService;
        _gameFileService = gameFileService;
        _archiveManager = archiveManager;
    }

    /// <summary>
    /// Builds bounding boxes for all sectors matching the provided mode.
    /// </summary>
    /// <param name="mode">The sectors to build bounds for.</param>
    /// <param name="progressService">The <see cref="IProgressService"/> this operation will report to.
    /// It is assumed that this operation is the only one reporting to this instance.</param>
    /// <param name="verbose">If true logs every missing resource</param>
    /// <returns>
    /// A result with status <see cref="ResultStatus.Error"/> if the services are not initialized or an
    /// unexpected error occurs, <see cref="ResultStatus.Warning"/> if one or more sectors fail or produce
    /// warnings, and <see cref="ResultStatus.Ok"/> otherwise.
    /// </returns>
    public async Task<Result> BuildAllSectorInfo(BuildBoundsMode mode, IProgressService? progressService = null, bool verbose = false)
    {
        if (!_cacheService.IsInitialized)
            return new Result(ResultStatus.Error, "Cache service is not initialized!");

        var result = new Result
        {
            Status = ResultStatus.Ok
        };

        try
        {
            progressService?.Reset();
            progressService?.AddSection(new ProgressSection(StartupProgressSection, 1));
            progressService?.AddSection(new ProgressSection(ProcessingProgressSection, 8));
            progressService?.AddTarget(StartupProgressSection, 1);

            List<ResourcePath> vanillaSectors = [];
            List<ResourcePath> moddedSectors = [];

            switch (mode)
            {
                case BuildBoundsMode.All:
                    vanillaSectors = GetVanillaSectors();
                    moddedSectors = GetModdedSectors();
                    break;
                case BuildBoundsMode.Vanilla:
                    vanillaSectors = GetVanillaSectors();
                    break;
                case BuildBoundsMode.RebuildModded:
                    moddedSectors = GetModdedSectors();
                    break;
                case BuildBoundsMode.MissingModded:
                    var cachedModdedBoundsResult = _cacheService.GetAllEntries(CacheDatabase.ModdedBounds);
                    if (cachedModdedBoundsResult.Status == ResultStatus.Error || cachedModdedBoundsResult.Data == null)
                    {
                        result.Status = ResultStatus.Error;
                        result.AddMessage($"Failed to get cached modded bounds: {cachedModdedBoundsResult.Message}");
                        return result;
                    }

                    var cachedModdedBounds = cachedModdedBoundsResult.Data.Select(x => x.Key).ToList();
                    moddedSectors = GetModdedSectors().Except(cachedModdedBounds).ToList();
                    break;
            }

            var sectors = vanillaSectors.Distinct()
                .Select(x => (Path: x, Database: CacheDatabase.VanillaBounds))
                .Concat(moddedSectors.Distinct()
                    .Select(x => (Path: x, Database: CacheDatabase.ModdedBounds)))
                .ToList();

            progressService?.AddTarget(ProcessingProgressSection, (uint)sectors.Count);
            progressService?.AddProgress(StartupProgressSection, 1);

            var startListeningResult = _cacheService.StartListening();
            if (startListeningResult.Status == ResultStatus.Error)
            {
                result.Status = ResultStatus.Error;
                result.AddMessage(startListeningResult.Message);
                return result;
            }

            var tasks = new ConcurrentBag<(ResourcePath, Result)>();
            try
            {
                var pOptions = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount * 3
                };
                await Parallel.ForEachAsync(sectors, pOptions, async (sector, _) =>
                {
                    var res = await BuildSectorInfo(sector.Path, sector.Database, verbose);
                    progressService?.AddProgress(ProcessingProgressSection, 1);
                    tasks.Add((sector.Path, res));
                });
            }
            finally
            {
                var stopListeningResult = _cacheService.StopListening();
                if (stopListeningResult.Status == ResultStatus.Error)
                {
                    result.Status = ResultStatus.Error;
                    result.AddMessage(stopListeningResult.Message);
                }
            }

            foreach (var sectorRes in tasks)
            {
                switch (sectorRes.Item2.Status)
                {
                    case ResultStatus.Error:
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"Failed to build bounds for {sectorRes.Item1}: {sectorRes.Item2.Message}");
                        break;
                    case ResultStatus.Warning:
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"Warning when building bounds for {sectorRes.Item1}: {sectorRes.Item2.Message}");
                        break;
                }
            }

            if (mode is BuildBoundsMode.Vanilla or BuildBoundsMode.All)
            {
                var metadataResult = _cacheService.SetMetaDataVanillaBoundsStatus(true);
                if (metadataResult.Status == ResultStatus.Error)
                {
                    result.Status = ResultStatus.Error;
                    result.AddMessage(metadataResult.Message);
                }
            }

            return result;
        }
        catch (Exception e)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Failed to build sector bounds: {e.Message}");
            return result;
        }
    }

    /// <summary>
    /// Builds an accurate bounding box for the given sector and writes it to the given database.
    /// </summary>
    /// <param name="sectorPath">Path to the sector within the archives.</param>
    /// <param name="database">Database to save the output to.</param>
    /// <param name="verbose">If true logs every missing resource</param>
    /// <returns>
    /// A result with status <see cref="ResultStatus.Error"/> if the sector cannot be loaded or an unexpected
    /// error occurs, <see cref="ResultStatus.Warning"/> if part of the sector could not be resolved and only
    /// position data was used, and <see cref="ResultStatus.Ok"/> otherwise.
    /// </returns>
    public async Task<Result> BuildSectorInfo(ResourcePath sectorPath, CacheDatabase? database, bool verbose = false)
    {
        var result = new Result
        {
            Status = ResultStatus.Ok
        };

        try
        {
            var sectorResult = _gameFileService.GetResource<VSSector>(sectorPath);
            if (sectorResult.Status == ResultStatus.Error || sectorResult.Data == null)
            {
                result.Status = ResultStatus.Error;
                result.AddMessage($"Failed to get sector {sectorPath}: {sectorResult.Message}");
                return result;
            }

            if (sectorResult.Status == ResultStatus.Warning)
            {
                result.Status = ResultStatus.Warning;
                if (!string.IsNullOrEmpty(sectorResult.Message))
                    result.AddMessage(sectorResult.Message);
            }

            var sector = sectorResult.Data;
            var sectorInfo = new VSSectorInfo();
            var sectorBounds = new Vector3MinMax();

            foreach (var nodeDataEntry in sector.NodeData)
            {
                object node = sector.Nodes[nodeDataEntry.NodeIndex];

                if (node is VSCookedNode cookedNode)
                {
                    if (nodeDataEntry.InnerNodeIndex < cookedNode.InnerNodes.Length)
                        node = cookedNode.InnerNodes[nodeDataEntry.InnerNodeIndex];
                    else
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"Nodedata at index {sector.NodeData.IndexOf(nodeDataEntry)} inner node index {nodeDataEntry.InnerNodeIndex} is out of range. Using positional data only.");
                    }
                }
                
                switch (node)
                {
                    case IVSResourceNode resNode:
                        var resNodeResult = ApplyResourceNode(resNode, nodeDataEntry, sectorBounds, verbose);
                        result.Status = resNodeResult.Status > result.Status ? resNodeResult.Status : result.Status;
                        result.AddMessage(resNodeResult.Message);
                        break;
                    case IVSCollisionNode collisionNode:
                        var colNodeResult = await ApplyCollisionNode(collisionNode, sectorBounds, verbose);
                        result.Status = colNodeResult.Status > result.Status ? colNodeResult.Status : result.Status;
                        result.AddMessage(colNodeResult.Message);
                        break;
                    default:
                        sectorBounds.AddPoints(nodeDataEntry.Transforms);
                        break;
                }
            }
            

            sectorInfo.BoundingBox = sectorBounds.GetBoundingBox(1);

            if (database != null)
                _cacheService.WriteEntry(new WriteCacheRequest(sectorPath, MessagePackSerializer.Serialize(sectorInfo), database.Value));

            return result;
        }
        catch (Exception e)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Failed to build bounding box for {sectorPath}: {e.Message}");
            return result;
        }
    }

    private List<ResourcePath> GetVanillaSectors() =>
        _archiveManager.GetGameArchives()
            .SelectMany(x => x.Files.Values
                .Where(y => y.Extension == ".streamingsector")
                .Select(y => (ResourcePath)y.FileName))
            .ToList();

    private List<ResourcePath> GetModdedSectors() =>
        _archiveManager.GetModArchives()
            .SelectMany(x => x.Files.Values
                .Where(y => y.Extension == ".streamingsector")
                .Select(y => (ResourcePath)y.FileName))
            .ToList();

    private static void AddObbBounds(ref Vector3 min, ref Vector3 max, OrientedBoundingBox obb)
    {
        foreach (var corner in obb.GetCorners())
        {
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }
    }

    private Result ApplyResourceNode(IVSResourceNode resourceNode, VSNodeData nodeData, Vector3MinMax sectorBounds, bool verbose = false)
    {
        var result = new Result();
        var lowerExt = Path.GetExtension((resourceNode.ResourcePath.GetResolvedText() ?? string.Empty).ToLowerInvariant());

        switch (lowerExt)
        {
            case ".mesh":
            case ".w2mesh":
            {
                var meshResult = _gameFileService.GetResource<VSMesh>(resourceNode.ResourcePath);
                if (meshResult.Status == ResultStatus.Error || meshResult.Data == null)
                {
                    if (verbose)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage(
                            $"Failed to get mesh {resourceNode.ResourcePath}, using only position data: {meshResult.Message}");
                    }
                    
                    sectorBounds.AddPoints(nodeData.Transforms);
                    return result;
                }

                var mesh = meshResult.Data;
                foreach (var transform in nodeData.Transforms)
                {
                    var transformMatrix = Matrix.Scaling(transform.Scale) *
                                          Matrix.RotationQuaternion(transform.Rotation) *
                                          Matrix.Translation(transform.Position);

                    foreach (var submesh in mesh.SubMeshes)
                    {
                        var transformedObb = new OrientedBoundingBox(submesh.BoundingBox);
                        transformedObb.Transform(transformMatrix);
                        sectorBounds.AddPoints(transformedObb.GetCorners());
                    }
                }

                break;
            }
            default:
                sectorBounds.AddPoints(nodeData.Transforms);
                break;
        }

        return result;
    }

    private async Task<Result> ApplyCollisionNode(IVSCollisionNode collisionNode, Vector3MinMax sectorBounds, bool verbose = false)
    {
        var result = new Result();
        
        foreach (var actor in collisionNode.Actors)
        {
            var actorTransformMatrix = Matrix.Scaling(actor.Transform.Scale) *
                                       Matrix.RotationQuaternion(actor.Transform.Rotation) *
                                       Matrix.Translation(actor.Transform.Position);

            foreach (var shape in actor.Shapes)
            {
                var shapeTransformMatrix = Matrix.Scaling(new Vector3(1, 1, 1)) *
                                           Matrix.RotationQuaternion(shape.Transform.Rotation) *
                                           Matrix.Translation(shape.Transform.Position);
                var summedTransformMatrix = shapeTransformMatrix * actorTransformMatrix;
                switch (shape)
                {
                    case VSCollisionMeshShape meshShape:
                        var collisionMeshResult = await _gameFileService.GetPhysXMesh(collisionNode.SectorHash, meshShape.Hash);
                        if (collisionMeshResult.Status == ResultStatus.Error || collisionMeshResult.Data == null)
                        {
                            if (verbose)
                            {
                                result.Status = ResultStatus.Warning;
                                result.AddMessage(
                                    $"Failed to get collision mesh at sector hash {collisionNode.SectorHash} : shape hash {meshShape.Hash}, using only position data: {collisionMeshResult.Message}");
                            }
                            sectorBounds.AddPoints(shape.Transform.Position + actor.Transform.Position);
                            continue;
                        }

                        foreach (var submesh in collisionMeshResult.Data.SubMeshes)
                        {
                            var obb = new OrientedBoundingBox(submesh.BoundingBox);
                            obb.Transform(summedTransformMatrix);
                            sectorBounds.AddPoints(obb.GetCorners());
                        }
                        break;
                    case VSCollisionBoxShape:
                        var collisionBox = new OrientedBoundingBox(-shape.Transform.Scale, shape.Transform.Scale);
                        collisionBox.Transform(summedTransformMatrix);
                        sectorBounds.AddPoints(collisionBox.GetCorners());
                        break;
                    case VSCollisionCapsuleShape:
                        var height = shape.Transform.Scale.Y + 2 * actor.Transform.Scale.X;
                        var shapeSizeAsBox = new Vector3(shape.Transform.Scale.X, shape.Transform.Scale.X, height / 2f);

                        var capsuleObb = new OrientedBoundingBox(-shapeSizeAsBox, shapeSizeAsBox);
                        capsuleObb.Transform(summedTransformMatrix);
                        sectorBounds.AddPoints(capsuleObb.GetCorners());
                        break;
                    case VSCollisionSphereShape:
                        var sphereObb = new OrientedBoundingBox(new Vector3(-shape.Transform.Scale.X), new Vector3(shape.Transform.Scale.X));
                        sphereObb.Transform(summedTransformMatrix);
                        sectorBounds.AddPoints(sphereObb.GetCorners());
                        break;
                    default:
                        throw new NotImplementedException($"Collision Shape {shape.GetType()} is not supported");
                }
            }
        }

        return result;
    }
}
