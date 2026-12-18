using DynamicData.Kernel;
using MessagePack;
using SharpDX;
using VolumetricSelection2077.Core.Converters.Simple;
using VolumetricSelection2077.Core.Enums;
using VolumetricSelection2077.Core.Extensions;
using VolumetricSelection2077.Core.Models;
using VolumetricSelection2077.Core.Services;
using WolvenKit.Common;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;
using Quaternion = SharpDX.Quaternion;
using Vector3 = SharpDX.Vector3;
using V2310 = WolvenKit.RED4.Types.Legacy.V2310;

namespace VolumetricSelection2077.Core.Parsers;

public class VSSectorParser : IVSSectorParser
{
    private readonly ICacheService _cacheService;
    private readonly IArchiveManager _archiveManager;
    
    public VSSectorParser(
        ICacheService cacheService,
        IArchiveManager archiveManager)
    {
        _cacheService = cacheService;
        _archiveManager = archiveManager;
    }
    
    /// <summary>
    /// Parses a CR2W file into an VSSector
    /// </summary>
    /// <param name="input"></param>
    /// <returns>Result containing the parsed VSSector, with any warnings collected in the message</returns>
    public Result<VSSector> ParseFromCR2W(CR2WFile input)
    {
        var result = new Result<VSSector>();
        var warnings = new List<string>();
        
        if (input.RootChunk is not worldStreamingSector sector)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage("Input file is not a world streaming sector");
            return result;
        }

        if (sector.Version != 62 && sector.Version != 68)
        {
            result.Status = ResultStatus.Error;
            result.AddMessage($"Sector version {sector.Version} is not supported");
            return result;
        }
        
    
        foreach (var efile in input.EmbeddedFiles)
        {
            if ((efile?.FileName.ToString()?.EndsWith(".mesh") ?? false) || (efile?.FileName.ToString()?.EndsWith(".w2mesh") ?? false))
            {
                var parsedMesh = VSMeshParser.ParseFromEmbedded(efile);
                if (parsedMesh is null)
                {
                    warnings.Add($"Failed to parse embedded file {efile.FileName}");
                    continue;
                }
                var writeResult = _cacheService.WriteSingleEntry(new WriteCacheRequest(efile.FileName, MessagePackSerializer.Serialize(parsedMesh)));
                if (writeResult.Status == ResultStatus.Error)
                    warnings.Add($"Failed to write embedded mesh {efile.FileName} to cache: {writeResult.Message}");
            }
        }
        
        var nodes = new VSNode[sector.Nodes.Count];
        

        int nodeIndex = 0;
        foreach (var node in sector.Nodes)
        {
            VSNode parsedNode;

            switch (node.Chunk)
            {
                case worldMeshNode meshNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = meshNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case V2310.worldInstancedMeshNode instancedMeshNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = instancedMeshNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldInstancedOccluderNode instancedOccluderNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = instancedOccluderNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldTerrainMeshNode terrainMeshNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = terrainMeshNode.MeshRef.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldBendedMeshNode bendedMeshNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = bendedMeshNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldPhysicalDestructionNode destructionNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = destructionNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldFoliageNode foliageNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = foliageNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldStaticOccluderMeshNode staticOccluderMeshNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = staticOccluderMeshNode.Mesh.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldStaticDecalNode staticDecalNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = staticDecalNode.Material.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldEffectNode effectNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = effectNode.Effect.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldStaticParticleNode staticParticleNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = staticParticleNode.ParticleSystem.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldPrefabNode prefabNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = prefabNode.Prefab.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldEntityNode entityNode:
                    parsedNode = new VSResourceNode
                    {
                        ResourcePath = entityNode.EntityTemplate.DepotPath.GetResolvedText() ?? ""
                    };
                    break;

                case worldCollisionNode collisionNode:
                    var collisionActorBuffer = collisionNode.CompiledData.Data as CollisionBuffer;
                    var shapesByActor = new VSCollisionShape[collisionNode.NumActors][];

                    var actorIndex = 0;
                    foreach (var actor in collisionActorBuffer.Actors)
                    {
                        var actorTransform = new VSTransform
                        {
                            Position = FixedPointVector3Converter.PosBitsToVec3(actor.Position),
                            Rotation = actor.Orientation.ToSDXQ(),
                            Scale = actor.Scale.ToSDXV3()
                        };

                        var shapes = new VSCollisionShape[actor.Shapes.Count];
                        var shapesIndex = 0;

                        foreach (var shape in actor.Shapes)
                        {
                            VSCollisionShape vsShape;
                            
                            switch (shape.ShapeType.GetEnumValue())
                            {
                                case WolvenKit.RED4.Types.Enums.physicsShapeType.Box:
                                    var boxShape = shape as CollisionShapeSimple;
                                    vsShape = new VSCollisionBoxShape
                                    {
                                        Size = boxShape!.Size.ToSDXV3()
                                    };
                                    break;
                                case WolvenKit.RED4.Types.Enums.physicsShapeType.Sphere:
                                    var sphereShape = shape as CollisionShapeSimple;
                                    vsShape = new VSCollisionSphereShape
                                    {
                                        Size = sphereShape!.Size.ToSDXV3()
                                    };
                                    break;
                                case WolvenKit.RED4.Types.Enums.physicsShapeType.Capsule:
                                    var capsuleShape = shape as CollisionShapeSimple;
                                    vsShape = new VSCollisionCapsuleShape
                                    {
                                        Size = capsuleShape!.Size.ToSDXV3()
                                    };
                                    break;
                                case WolvenKit.RED4.Types.Enums.physicsShapeType.ConvexMesh:
                                case WolvenKit.RED4.Types.Enums.physicsShapeType.TriangleMesh:
                                    var meshShape = shape as CollisionShapeMesh;
                                    vsShape = new VSCollisionMeshShape
                                    {
                                        Hash = meshShape!.Hash
                                    };
                                    break;
                                default:
                                    warnings.Add($"Invalid shape type: {shape.ShapeType}");
                                    continue;
                            }

                            vsShape.Transform.Position = shape.Position.ToSDXV3();
                            vsShape.Transform.Rotation = shape.Rotation.ToSDXQ();
                            FoldActorTransform(vsShape, actorTransform);

                            shapes[shapesIndex] = vsShape;

                            shapesIndex++;
                        }

                        shapesByActor[actorIndex] = shapes;

                        actorIndex++;
                    }

                    parsedNode = new VSCollisionNode
                    {
                        SectorHash = collisionNode.SectorHash,
                        Shapes = shapesByActor
                    };
                    break;
                case worldCookedAcousticSectorNode cookedAcousticSectorNode:
                    if (cookedAcousticSectorNode.Buffer.Data is not worldCookedAcousticSectorNodeBuffer
                        cookedAcousticSectorNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedAcousticSectorNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedAcousticSectorNodeBuffer)} got {cookedAcousticSectorNode.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    parsedNode = new VSCookedNode
                    {
                        InnerNodes =
                        [
                            .. cookedAcousticSectorNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                { ResourcePath = innerNode.Data.DepotPath.GetResolvedText() ?? "" })
                        ]
                    };
                    break;
                case worldCookedBendedMeshNode cookedBendedMeshNode:
                    if (cookedBendedMeshNode.Buffer.Data is not worldCookedBendedMeshNodeBuffer
                        cookedBendedMeshNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedBendedMeshNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedBendedMeshNodeBuffer)} got {cookedBendedMeshNode.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    parsedNode = new VSCookedNode
                    {
                        InnerNodes =
                        [
                            .. cookedBendedMeshNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                { ResourcePath = innerNode.Mesh.DepotPath.GetResolvedText() ?? "" })
                        ]
                    };
                    break;
                case worldCookedMeshNode cookedMeshNode:
                    switch(cookedMeshNode.Buffer.Data)
                    {
                        case worldCookedStaticMeshNodeBuffer cookedStaticMeshNodeBuffer:
                            parsedNode = new VSCookedNode
                            {
                                InnerNodes =
                                [
                                    .. cookedStaticMeshNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                        { ResourcePath = innerNode.Mesh.DepotPath.GetResolvedText() ?? "" })
                                ]
                            };
                            break;
                        case worldCookedGenericProxyMeshNode_Buffer cookedGenericProxyMeshNodeBuffer:
                            parsedNode = new VSCookedNode
                            {
                                InnerNodes =
                                [
                                    .. cookedGenericProxyMeshNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                        { ResourcePath = innerNode.Mesh.DepotPath.GetResolvedText() ?? "" })
                                ]
                            };
                            break;
                        default:
                            result.Status = ResultStatus.Warning;
                            result.AddMessage($"{typeof(worldCookedMeshNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedStaticMeshNodeBuffer)} or {typeof(worldCookedGenericProxyMeshNode_Buffer)} got {cookedMeshNode.Buffer.Data.GetType()}");
                            parsedNode = new VSNode();
                            break;
                    }
                    break;
                case worldCookedStaticDecalNode cookedStaticDecalNode:
                    if (cookedStaticDecalNode.Buffer.Data is not worldCookedStaticDecalNodeBuffer
                        cookedStaticDecalNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedStaticDecalNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedStaticDecalNodeBuffer)} got {cookedStaticDecalNode.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    parsedNode = new VSCookedNode
                    {
                        InnerNodes =
                        [
                            .. cookedStaticDecalNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                { ResourcePath = innerNode.Material.DepotPath.GetResolvedText() ?? "" })
                        ]
                    };
                    break;
                case worldInstancedMeshNode cookedInstancedMeshNode:
                    if (cookedInstancedMeshNode.Buffer.Data is not worldInstancedMeshNodeBuffer
                        cookedInstancedMeshNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldInstancedMeshNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldInstancedMeshNodeBuffer)} got {cookedInstancedMeshNode.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    parsedNode = new VSCookedNode
                    {
                        InnerNodes =
                        [
                            .. cookedInstancedMeshNodeBuffer.InnerNodes.Select(innerNode => new VSInnerResourceNode
                                { ResourcePath = innerNode.Mesh.DepotPath.GetResolvedText() ?? "" })
                        ]
                    };
                    break;
                case worldCookedCollisionNode cookedCollisionNode:
                    if (cookedCollisionNode.Buffer.Data is not worldCookedCollisionInfoBuffer
                        cookedCollisionInfoBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedCollisionNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedCollisionInfoBuffer)} got {cookedCollisionNode.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    if (cookedCollisionNode.CompiledData.Buffer.Data is not worldCookedCollisionNodeBuffer
                        cookedCollisionNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedCollisionNode)} at index {nodeIndex} contains invalid buffer: expected {typeof(worldCookedCollisionNodeBuffer)} got {cookedCollisionNode.CompiledData.Buffer.Data.GetType()}");
                        parsedNode = new VSNode();
                        break;
                    }

                    if (cookedCollisionInfoBuffer.CollisionNodeInfos.Count !=
                        cookedCollisionNodeBuffer.CollisionNodes.Count)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldCookedCollisionNode)} at index {nodeIndex} contains invalid buffers: collision info and collision inner node counts do not match");
                        parsedNode = new VSNode();
                        break;
                    }
                    
                    
                    parsedNode = new VSCookedNode
                    {
                        InnerNodes = new IVSInnterNode[cookedCollisionInfoBuffer.CollisionNodeInfos.Count]
                    };

                    for (var i = 0; i < cookedCollisionInfoBuffer.CollisionNodeInfos.Count; i++)
                    {
                        var info = cookedCollisionInfoBuffer.CollisionNodeInfos[i];
                        var innerNode = cookedCollisionNodeBuffer.CollisionNodes[i];

                        var vsInnerNode = new VSInnerCollisionNode
                        {
                            SectorHash = info.SectorHash,
                            Shapes = new VSCollisionShape[innerNode.Actors.Count][]
                        };

                        for (var cookedActorIndex = 0; cookedActorIndex < innerNode.Actors.Count; cookedActorIndex++)
                        {
                            var actor = innerNode.Actors[cookedActorIndex];
                            var actorTransform = new VSTransform
                            {
                                Position = actor.Transform.Position.ToSDXV3(),
                                Rotation = actor.Transform.Orientation.ToSDXQ(),
                                Scale = innerNode.Scales.TryGetElementAt(actor.ScaleIndex, out var wScale)
                                    ? wScale!.ToSDXV3()
                                    : new Vector3(1)
                            };

                            var shapes = new VSCollisionShape[actor.ShapeCount];

                            for (var si = 0; si < actor.ShapeCount; si++)
                            {
                                var appliedShapeIndex = si + actor.ShapeStartIndex;
                                var shape = innerNode.Shapes[(int)(uint)innerNode.ShapeIndices[appliedShapeIndex]];

                                var vsShape = VSCollisionShapeFromCollisionSourceKey(shape.CollisionSourceKey);
                                
                                if (innerNode.ShapePositions.TryGetElementAt(shape.ShapePositionIndex,
                                        out var position))
                                    vsShape.Transform.Position = position!.ToSDXV3();

                                if (innerNode.ShapeRotations.TryGetElementAt(shape.ShapeRotationIndex,
                                        out var rotation))
                                    vsShape.Transform.Rotation = rotation!.ToSDXQ();

                                FoldActorTransform(vsShape, actorTransform);

                                shapes[si] = vsShape;
                            }

                            vsInnerNode.Shapes[cookedActorIndex] = shapes;
                        }

                        ((VSCookedNode)parsedNode).InnerNodes[i] = vsInnerNode;
                    }
                    break;
                default:
                    parsedNode = new VSNode();
                    break;
            }

            parsedNode.DebugName = node.Chunk?.DebugName.GetResolvedText() ?? "";
            parsedNode.Type = node.Chunk?.GetType().Name ?? "Unknown";

            nodes[nodeIndex] = parsedNode;
            nodeIndex++;
        }


        var nodeDataBuffer = sector.NodeData.Data as worldNodeDataBuffer;
        var nodeDataOut = new VSNodeData[nodeDataBuffer.Count];
        
        int nodeDataIndex = 0;
        foreach (var nodeDataEntry in nodeDataBuffer)
        {
            VSTransform[] transforms = [];
            BoundingBox? nodeBoundingBox = null;
            
            switch (sector.Nodes[(int)(uint)nodeDataEntry.NodeIdx].Chunk)
            {
                case worldInstancedMeshNode cookedInstancedMeshNode:
                    if (cookedInstancedMeshNode.Buffer.Data is not worldInstancedMeshNodeBuffer
                        cookedInstancedMeshNodeBuffer)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldInstancedMeshNode)} at node data index {nodeDataIndex} contains invalid buffer: expected {typeof(worldInstancedMeshNodeBuffer)} got {cookedInstancedMeshNode.Buffer.Data?.GetType()}");
                        break;
                    }

                    if (cookedInstancedMeshNode.CookedWorldTransformsBuffer.Buffer
                            .Data is not WorldTransformsBuffer wtb)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldInstancedMeshNode)} at node data index {nodeDataIndex} contains invalid buffer: expected {typeof(WorldTransformsBuffer)} got {cookedInstancedMeshNode.CookedWorldTransformsBuffer.Buffer.Data?.GetType()}");
                        break;
                    }

                    if (nodeDataEntry is not worldCompiledNodeInstanceSetupInfo v68NodeData)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldInstancedMeshNode)} at node data index {nodeDataIndex} contains invalid node data");
                        break;
                    }

                    if (cookedInstancedMeshNodeBuffer.InnerNodes.Count <= v68NodeData.InstanceIndex ||
                        cookedInstancedMeshNodeBuffer.TransformRanges.Count <= v68NodeData.InstanceIndex)
                    {
                        result.Status = ResultStatus.Warning;
                        result.AddMessage($"{typeof(worldInstancedMeshNode)} instance index at node data index {nodeDataIndex} is out of range");
                        break;
                    }

                    var transformRange = cookedInstancedMeshNodeBuffer
                        .TransformRanges[(int)(uint)v68NodeData.InstanceIndex];

                    transforms = new VSTransform[transformRange.TransformCount];
                    for (var i = 0; i < transformRange.TransformCount; i++)
                    {
                        var appliedIndex = i + transformRange.TransformIndex;
                        if (wtb.Transforms.Count <= appliedIndex)
                        {
                            result.Status = ResultStatus.Warning;
                            result.AddMessage($"{typeof(worldInstancedMeshNode)} at node data index {nodeDataIndex}, transform index {appliedIndex} is out of range, no transforms will be applied");
                            transforms = [];
                            break;
                        }
                        var rt = wtb.Transforms[appliedIndex];
                        transforms[i] = new VSTransform
                        {
                            Position = rt.Transform.Position.ToSDXV3(),
                            Rotation = rt.Transform.Orientation.ToSDXQ(),
                            Scale = rt.Scale.ToSDXV3()
                        };
                    }
                    break;
                case V2310.worldInstancedMeshNode instancedNode:
                    transforms = new VSTransform[instancedNode.WorldTransformsBuffer.NumElements];
                    var transformsInstancedBuffer = instancedNode.WorldTransformsBuffer.SharedDataBuffer.Chunk.Buffer.Data as V2310.WorldTransformsBuffer;
                    int transformsInstancedIndex = 0;
                    var instStart = (int)(uint)instancedNode.WorldTransformsBuffer.StartIndex;
                    var instCount = (int)(uint)instancedNode.WorldTransformsBuffer.NumElements;
                    for (var ii = 0; ii < instCount; ii++)
                    {
                        var transform = transformsInstancedBuffer.Transforms[instStart + ii];
                        transforms[transformsInstancedIndex] = new VSTransform()
                        {
                            Position = transform.Translation.ToSDXV3(),
                            Rotation = transform.Rotation.ToSDXQ(),
                            Scale = transform.Scale.ToSDXV3()
                        };
                        transformsInstancedIndex++;
                    }
                    break;
                case V2310.worldInstancedDestructibleMeshNode instancedDestructibleNode:
                    var sharedTransforms = (CookedInstanceTransformsBuffer)instancedDestructibleNode.CookedInstanceTransforms.SharedDataBuffer.Chunk!.Buffer.Data!;
                    transforms = new VSTransform[instancedDestructibleNode.CookedInstanceTransforms.NumElements];
                    for (var i = 0; i < instancedDestructibleNode.CookedInstanceTransforms.NumElements; i++)
                    {
                        var transform = sharedTransforms.Transforms[(int)(instancedDestructibleNode.CookedInstanceTransforms.StartIndex + i)];
                        transforms[i] = new VSTransform
                        {
                            Position = transform.Position.ToSDXV3() +
                                       nodeDataEntry.Transform.Position.ToSDXV3(),
                            Rotation = transform.Orientation.ToSDXQ() *
                                       nodeDataEntry.Transform.Orientation.ToSDXQ(),
                            Scale = nodeDataEntry.Scale.ToSDXV3()
                        };
                    }

                    break;
                case worldInstancedDestructibleMeshNode instancedDestructibleNode:
                    transforms = new VSTransform[instancedDestructibleNode.InstanceTransforms.Count];
                    for (var i = 0; i < instancedDestructibleNode.InstanceTransforms.Count; i++)
                    {
                        var transform = instancedDestructibleNode.InstanceTransforms[i];
                        transforms[i] = new VSTransform
                        {
                            Position = transform.Position.ToSDXV3() +
                                       nodeDataEntry.Transform.Position.ToSDXV3(),
                            Rotation = transform.Orientation.ToSDXQ() *
                                       nodeDataEntry.Transform.Orientation.ToSDXQ(),
                            Scale = nodeDataEntry.Scale.ToSDXV3()
                        };
                    }

                    break;
                case worldFoliageNode instancedFoliageNode:
                    transforms = new VSTransform[instancedFoliageNode.PopulationSpanInfo.StancesCount];
                    
                    FoliageBuffer fb;
                    
                    if (instancedFoliageNode.FoliageResource.Flags == InternalEnums.EImportFlags.Embedded)
                    {
                        var foliageResourceFile = input.EmbeddedFiles.FirstOrDefault(efile =>
                            efile.FileName == instancedFoliageNode.FoliageResource.DepotPath);
                        
                        if (foliageResourceFile.Content is not worldFoliageCompiledResource wfcr)
                        {
                            warnings.Add($"Embedded resource {instancedFoliageNode.FoliageResource.DepotPath} is not worldFoliageCompiledResource!");
                            goto DefaultLabel;
                        }
                    
                        if (wfcr.DataBuffer.Data is not FoliageBuffer foliagebuffer)
                        {
                            warnings.Add("Failed to process worldFoliage resource, Data is not FoliageBuffer!");
                            goto DefaultLabel;
                        }

                        fb = foliagebuffer;
                        
                    }
                    else
                    {
                        var foliageCR2W = _archiveManager.GetCR2WFile(instancedFoliageNode.FoliageResource.DepotPath);
                        if (foliageCR2W is null)
                        {
                            warnings.Add($"Failed to get {instancedFoliageNode.FoliageResource.DepotPath} from archive files!");
                            goto DefaultLabel;
                        }
        
                        if (foliageCR2W.RootChunk is not worldFoliageCompiledResource { DataBuffer.Data: FoliageBuffer foliageBuffer })
                        {
                            warnings.Add($"Failed to get {instancedFoliageNode.FoliageResource.DepotPath} is not worldFoliageCompiledResource!");
                            goto DefaultLabel;
                        }
                        
                        fb = foliageBuffer;
                    }
                    
                    int foliageTransformIndex = 0;
                    var folStart = (int)(uint)instancedFoliageNode.PopulationSpanInfo.StancesBegin;
                    var folCount = (int)(uint)instancedFoliageNode.PopulationSpanInfo.StancesCount;
                    for (var fi = 0; fi < folCount; fi++)
                    {
                        var transform = fb.Populations[folStart + fi];
                        transforms[foliageTransformIndex] = new VSTransform()
                        {
                            Position = transform.Position.ToSDXV3() +
                                       nodeDataEntry.Transform.Position.ToSDXV3(),
                            Rotation = new Quaternion(transform.Rotation.X, transform.Rotation.Y,
                                transform.Rotation.Z, transform.Rotation.W),
                            Scale = new Vector3(transform.Scale, transform.Scale, transform.Scale)
                        };
                        foliageTransformIndex++;
                    }
                    nodeBoundingBox = new BoundingBox(instancedFoliageNode.FoliageLocalBounds.Min.ToSDXV3() + nodeDataEntry.Transform.Position.ToSDXV3(),
                        instancedFoliageNode.FoliageLocalBounds.Max.ToSDXV3() + nodeDataEntry.Transform.Position.ToSDXV3());
                    break;
                case worldInstancedOccluderNode instancedOccluderNode:
                    transforms = new VSTransform[instancedOccluderNode.Buffer.Count];
                    
                    int instancedOccluderInstanceIndex = 0;
                    foreach (var instance in instancedOccluderNode.Buffer)
                    {
                        var matrix = new Matrix()
                        {
                            M11 = instance.Unknown1.X,
                            M12 = instance.Unknown1.Y,
                            M13 = instance.Unknown1.Z,
                            M14 = instance.Unknown1.W,
                            M21 = instance.Unknown2.X,
                            M22 = instance.Unknown2.Y,
                            M23 = instance.Unknown2.Z,
                            M24 = instance.Unknown2.W,
                            M31 = instance.Unknown3.X,
                            M32 = instance.Unknown3.Y,
                            M33 = instance.Unknown3.Z,
                            M34 = instance.Unknown3.W,
                            M41 = instance.Unknown4.X,
                            M42 = instance.Unknown4.Y,
                            M43 = instance.Unknown4.Z,
                            M44 = instance.Unknown4.W
                        };

                        transforms[instancedOccluderInstanceIndex] = new VSTransform
                        {
                            Position = matrix.TranslationVector,
                            Scale = matrix.ScaleVector,
                            Rotation = Quaternion.RotationMatrix(matrix)
                        };
                        
                        instancedOccluderInstanceIndex++;
                    }   
                    break;
                default:
                    DefaultLabel:
                    {
                        transforms = new VSTransform[1];
                        transforms[0] = new VSTransform()
                        {
                            Position = nodeDataEntry.Transform.Position.ToSDXV3(),
                            Rotation = nodeDataEntry.Transform.Orientation.ToSDXQ(),
                            Scale = nodeDataEntry.Scale.ToSDXV3()
                        };
                    }
                    break;
            }
            
            nodeDataOut[nodeDataIndex] = new VSNodeData()
            {
                NodeIndex = (int)(uint)nodeDataEntry.NodeIdx,
                Transforms = transforms,
                AABB = nodeBoundingBox,
                InnerNodeIndex = nodeDataEntry is worldCompiledNodeInstanceSetupInfo v68SetupInfo ? (int)(uint)v68SetupInfo.InstanceIndex : -1
            };
            nodeDataIndex++;
        }

        result.Data = new VSSector()
        {
            Nodes = nodes,
            NodeData = nodeDataOut
        };
        result.Status = warnings.Count > 0 ? ResultStatus.Warning : ResultStatus.Ok;
        if (warnings.Count > 0)
            result.AddMessage(string.Join(Environment.NewLine, warnings));
        
        return result;
    }

    /// <summary>
    /// Composes a shape's local transform with its collision actor transform and stores the result on the shape.
    /// Shape dimensions stay in local space so consumers only need to apply <see cref="VSCollisionShape.Transform"/>.
    /// </summary>
    private static void FoldActorTransform(VSCollisionShape shape, VSTransform actorTransform)
    {
        // Primitive dimensions are stored separately, so only mesh shapes contribute a local scale here.
        var localScale = shape is VSCollisionMeshShape ? shape.Transform.Scale : new Vector3(1);

        var shapeMatrix = Matrix.Scaling(localScale) *
                          Matrix.RotationQuaternion(shape.Transform.Rotation) *
                          Matrix.Translation(shape.Transform.Position);

        var actorMatrix = Matrix.Scaling(actorTransform.Scale) *
                          Matrix.RotationQuaternion(actorTransform.Rotation) *
                          Matrix.Translation(actorTransform.Position);

        var combinedMatrix = shapeMatrix * actorMatrix;
        combinedMatrix.Decompose(out var scale, out var rotation, out var translation);

        shape.Transform = new VSTransform
        {
            Position = translation,
            Rotation = rotation,
            Scale = scale
        };
    }

    private static VSCollisionShape VSCollisionShapeFromCollisionSourceKey(PhysicsGeometryBaseData data)
    {
        switch (data)
        {
            case IPhysicsGeometrySizeData sizeData:
                VSCollisionShape sizeShape = data switch
                {
                    PhysicsGeometryBoxData => new VSCollisionBoxShape(),
                    PhysicsGeometryCapsuleData => new VSCollisionCapsuleShape(),
                    PhysicsGeometrySphereData => new VSCollisionSphereShape(),
                    _ => throw new ArgumentOutOfRangeException(nameof(data))
                };
                sizeShape.Size = sizeData.Size.ToSDXV3();
                return sizeShape;
            case IPhysicsGeometryHashData hashData:
                var meshShape = new VSCollisionMeshShape
                {
                    Hash = hashData.Hash
                };
                return meshShape;
            default:
                throw new ArgumentOutOfRangeException(nameof(data));
        }
    }
}