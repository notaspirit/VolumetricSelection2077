using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SharpDX;
using VolumetricSelection2077.Core.Converters.Simple;
using VolumetricSelection2077.Core.Enums;
using VolumetricSelection2077.Core.Extensions;
using VolumetricSelection2077.Core.Models;
using VolumetricSelection2077.Core.Models.WorldBuilder.Editor;
using VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Collision;
using VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Entity;
using VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Light;
using VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Mesh;
using VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Visual;
using VolumetricSelection2077.Core.Services;
using WolvenKit.Common;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W.JSON;
using WolvenKit.RED4.Types;
using Activator = System.Activator;
using Collision = VolumetricSelection2077.Core.Models.WorldBuilder.Spawn.Collision.Collision;
using Vector4 = SharpDX.Vector4;
using WEnums = WolvenKit.RED4.Types.Enums;
using V2310 = WolvenKit.RED4.Types.Legacy.V2310;

namespace VolumetricSelection2077.Core.Converters.Complex;

public class AxlRemovalToWorldBuilderConverter : IAxlRemovalToWorldBuilderConverter
{
    private readonly IGameFileService _gfs;
    private readonly IArchiveManager _archiveManager;
    private readonly List<string> _warnedTypes;
    private readonly Dictionary<string, List<string>> _embeddedResourcePaths;
    private readonly List<string> _messages = new();

    public AxlRemovalToWorldBuilderConverter(
        IGameFileService gfs,
        IArchiveManager archiveManager)
    {
        _gfs = gfs;
        _archiveManager =  archiveManager;
        _warnedTypes = new List<string>();
        _embeddedResourcePaths = new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// Converts an AXL removal file into a World Builder element tree.
    /// </summary>
    /// <param name="axlFile">The removal file to convert.</param>
    /// <param name="rootName">Name of the generated root element.</param>
    /// <param name="config">Conversion settings.</param>
    /// <returns>
    /// A result containing the generated root element and any embedded file paths that need to be extracted manually.
    /// Any warnings produced during conversion are collected in the message and set the status to
    /// <see cref="ResultStatus.Warning"/>.
    /// </returns>
    public Result<WBConversionResult> Convert(AxlRemovalFile axlFile, string rootName,
        WBConverterConfig config)
    {
        _warnedTypes.Clear();
        _embeddedResourcePaths.Clear();
        _messages.Clear();

        var root = new PositionableGroup
        {
            Name = rootName
        };

        foreach (var sector in axlFile.Streaming.Sectors)
        {
            if (sector.NodeDeletions.Count <= 0)
                continue;

            var worldSectorCR2W = _archiveManager.GetCR2WFile(sector.Path);
            if (worldSectorCR2W is not { RootChunk: worldStreamingSector wse })
            {
                Warn($"Failed to get sector {sector.Path}, no nodes from that sector will be added.");
                continue;
            }

            VSSector? worldSector = null;

            foreach (var node in sector.NodeDeletions)
            {
                var convertedNode = ConvertNode(node, worldSectorCR2W, ref worldSector, sector.Path, config);
                if (convertedNode.Count == 0)
                    continue;

                if (root.Children.OfType<PositionableGroup>().All(pg => pg.Name != node.Type))
                    root.Children.Add(new PositionableGroup
                    {
                        Name = node.Type
                    });
                var pg = root.Children.OfType<PositionableGroup>().First(pg => pg.Name == node.Type);
                pg.Children.AddRange(convertedNode);
            }
        }


        var converterResult = new WBConversionResult
        {
            RootElement = root,
            EmbeddedFiles = _embeddedResourcePaths.ToDictionary(
                kvp => kvp.Key,
                kvp => new List<string>(kvp.Value))
        };

        var result = new Result<WBConversionResult>
        {
            Status = _messages.Count > 0 ? ResultStatus.Warning : ResultStatus.Ok,
            Data = converterResult
        };
        if (_messages.Count > 0)
            result.AddMessage(string.Join(Environment.NewLine, _messages));
        return result;
    }

    private List<Element> ConvertNode(AxlRemovalNodeDeletion remNode, CR2WFile sectorCR2W,
        ref VSSector? worldSector, string sectorPath, WBConverterConfig config)
    {
        var spawnableElements = new List<Element>();

        var sector = (sectorCR2W.RootChunk as worldStreamingSector)!;

        if (sector.NodeData.Data is not worldNodeDataBuffer nodeData)
        {
            Warn($"Sector {sectorPath} has invalid node data, expected {typeof(worldNodeDataBuffer)} got {sector.NodeData.Data?.GetType()}");
            return spawnableElements;
        }

        if (!nodeData.IsInRange(remNode.Index))
        {
            Warn($"Node index {remNode.Index} is out of range for sector {sectorPath}. Skipping...");
            return spawnableElements;
        }

        var nodeDataEntry = nodeData[remNode.Index];
        var nodeIndex = (int)(uint)nodeDataEntry.NodeIdx;
        if (!sector.Nodes.TryGetElementAt((int)(uint)nodeDataEntry.NodeIdx, out var nodeHandle))
        {
            Warn($"Node definition index {nodeIndex} is out of range for sector {sectorPath}. Skipping...");
            return spawnableElements;
        }

        var node = nodeHandle!.Chunk;
        
        switch (node)
        {
            case worldStaticSoundEmitterNode soundEmitterNode:
                var spawnableSound = new SpawnableElement
                {
                    Name = GetSpawnableName(soundEmitterNode),
                    Spawnable = new Audio
                    {
                        Radius = soundEmitterNode.Radius,
                        EmitterMetadataName = soundEmitterNode.EmitterMetadataName,
                        ResourcePath = soundEmitterNode.Settings.Chunk?.EventsOnActive.Count > 0 ? soundEmitterNode.Settings.Chunk?.EventsOnActive[0].Event : "",
                        UseDoppler = soundEmitterNode.UseDoppler,
                        UsePhysicsObstruction = soundEmitterNode.UsePhysicsObstruction,
                    }
                };
                
                PopulateSpawnable(ref spawnableSound, nodeDataEntry);
                spawnableElements.Add(spawnableSound);
                break;
            case worldStaticLightNode lightNode:
                var spawnableLight = new SpawnableElement
                {
                    Name = GetSpawnableName(lightNode),
                    Spawnable = new Light
                    {
                        Color = new float[] { lightNode.Color.Red / 255f, lightNode.Color.Green / 255f, lightNode.Color.Blue / 255f },
                        Intensity = lightNode.Intensity,
                        InnerAngle = lightNode.InnerAngle,
                        OuterAngle = lightNode.OuterAngle,
                        Radius = lightNode.Radius,
                        CapsuleLength = lightNode.CapsuleLength,
                        AutoHideDistance = lightNode.AutoHideDistance,
                        FlickerStrength = lightNode.Flicker.FlickerStrength,
                        FlickerPeriod = lightNode.Flicker.FlickerPeriod,
                        FlickerOffset = lightNode.Flicker.PositionOffset,
                        LightType = lightNode.Type,
                        LocalShadows = lightNode.EnableLocalShadows,
                        Temperature = lightNode.Temperature,
                        ScaleVolFog = lightNode.ScaleVolFog,
                        UseInParticles = lightNode.UseInParticles,
                        UseInTransparents = lightNode.UseInTransparents,
                        EV = lightNode.EV,
                        ShadowFadeDistance = lightNode.ShadowFadeDistance,
                        ShadowFadeRange = lightNode.ShadowFadeRange,
                        ContactShadows = lightNode.ContactShadows,
                        SpotCapsule = lightNode.SpotCapsule,
                        Softness = lightNode.Softness,
                        Attenuation = lightNode.Attenuation,
                        ClampAttenuation = lightNode.ClampAttenuation,
                        SceneSpecularScale = lightNode.SceneSpecularScale,
                        SceneDiffuse = lightNode.SceneDiffuse,
                        RoughnessBias = lightNode.RoughnessBias,
                        SourceRadius = lightNode.SourceRadius,
                        Directional = lightNode.Directional,
                    }
                };
                PopulateSpawnable(ref spawnableLight, nodeDataEntry);
                spawnableElements.Add(spawnableLight);
                break;
            case worldEntityNode entityNode:
                if ((string?)entityNode.EntityTemplate.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(entityNode.EntityTemplate.DepotPath, sectorPath, ref sectorCR2W);
                
                var rawEntTemplate = _archiveManager.GetCR2WFile(entityNode.EntityTemplate.DepotPath);
                if (rawEntTemplate?.RootChunk is not entEntityTemplate entTemplate)
                    return spawnableElements;

                var entAppearances = entTemplate.Appearances.Select(a => (string)a.Name).ToArray();
                var entAppearance = entityNode.AppearanceName == "default"
                    ? entTemplate.DefaultAppearance
                    : entityNode.AppearanceName;

                var spawnableEntity = new SpawnableElement
                {
                    Name = GetSpawnableName(entityNode),
                    Spawnable = new Entity
                    {
                        Appearance = entAppearance,
                        Appearances = entAppearances,
                        AppearanceIndex = entAppearances.ToList().IndexOf(entAppearance),
                        ResourcePath = entityNode.EntityTemplate.DepotPath.GetResolvedText() ?? string.Empty,
                        InstanceDataChanges = GetInstanceDataChanges(entityNode)
                    }
                };
                
                PopulateSpawnable(ref spawnableEntity, nodeDataEntry);
                spawnableElements.Add(spawnableEntity);
                break;
            case worldFoliageNode foliageNode:
                if ((string?)foliageNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(foliageNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                worldSector ??= GetSector(sectorPath);
                if (worldSector == null)
                    return spawnableElements;
                var foliageNodeDataEntry = worldSector.NodeData[remNode.Index];
                for (var i = 0; i < foliageNodeDataEntry.Transforms.Length; i++)
                {
                    if (remNode.ActorDeletions.Count != 0 && !remNode.ActorDeletions.Contains(i))
                        continue;

                    var transform = foliageNodeDataEntry.Transforms[i];

                    spawnableElements.Add(new SpawnableElement
                    {
                        Name = GetSpawnableName(foliageNode),
                        Spawnable = new Mesh
                        {
                            Position = new Vector4(transform.Position, 1),
                            EulerRotation = transform.Rotation,
                            Scale = transform.Scale,
                            
                            PrimaryRange = nodeDataEntry.StreamingDistance,
                            SecondaryRange = nodeDataEntry.SecondaryRefPointDistance,
                    
                            ResourcePath = foliageNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                            Appearance = foliageNode.MeshAppearance,
                        }
                    });
                }
                break;
            case worldInstancedDestructibleMeshNode instancedDestructibleMeshNode:
                if ((string?)instancedDestructibleMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(instancedDestructibleMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                worldSector ??= GetSector(sectorPath);
                if (worldSector == null)
                    return spawnableElements;
                var instancedDestructibleMeshNodeDataEntry = worldSector.NodeData[remNode.Index];
                for (var i = 0; i < instancedDestructibleMeshNodeDataEntry.Transforms.Length; i++)
                {
                    if (remNode.ActorDeletions.Count != 0 && !remNode.ActorDeletions.Contains(i))
                        continue;

                    var transform = instancedDestructibleMeshNodeDataEntry.Transforms[i];

                    SpawnableElement instDestMeshNode;
                    switch (config.DestructibleMeshTreatment)
                    {
                        case DestructibleMeshTreatment.DynamicMesh:
                            instDestMeshNode = new SpawnableElement
                            {
                                Name = GetSpawnableName(instancedDestructibleMeshNode),
                                Spawnable = new DynamicMesh
                                {
                                    Position = new Vector4(transform.Position, 1),
                                    EulerRotation = transform.Rotation,
                                    Scale = transform.Scale,
                    
                                    CastLocalShadows = instancedDestructibleMeshNode.CastLocalShadows,
                                    CastShadows = instancedDestructibleMeshNode.CastShadows,
                    
                                    PrimaryRange = nodeDataEntry.StreamingDistance,
                                    SecondaryRange = nodeDataEntry.SecondaryRefPointDistance,
                    
                                    ResourcePath = instancedDestructibleMeshNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                                    Appearance = instancedDestructibleMeshNode.MeshAppearance,
                                }
                            };
                            break;
                        case DestructibleMeshTreatment.StaticMesh:
                            instDestMeshNode = new SpawnableElement
                            {
                                Name = GetSpawnableName(instancedDestructibleMeshNode),
                                Spawnable = new Mesh()
                                {
                                    Position = new Vector4(transform.Position, 1),
                                    EulerRotation = transform.Rotation,
                                    Scale = transform.Scale,
                    
                                    CastLocalShadows = instancedDestructibleMeshNode.CastLocalShadows,
                                    CastShadows = instancedDestructibleMeshNode.CastShadows,
                    
                                    PrimaryRange = nodeDataEntry.StreamingDistance,
                                    SecondaryRange = nodeDataEntry.SecondaryRefPointDistance,
                    
                                    ResourcePath = instancedDestructibleMeshNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                                    Appearance = instancedDestructibleMeshNode.MeshAppearance,
                                }
                            };
                            break;
                        default:
                            throw new NotImplementedException($"Destructible Mesh Treatment {config.DestructibleMeshTreatment} is not implemented.");
                    }
                    spawnableElements.Add(instDestMeshNode);
                }
                break;
            case worldPhysicalDestructionNode destructionNode:
                if ((string?)destructionNode.Mesh.DepotPath is null)
                    return spawnableElements;
                
                HandleEmbeddedResourceWarning(destructionNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                SpawnableElement spawnabledestructionMesh; 
                switch (config.DestructibleMeshTreatment)
                {
                    case DestructibleMeshTreatment.DynamicMesh:
                        spawnabledestructionMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(destructionNode),
                            Spawnable = new DynamicMesh
                            {
                                ResourcePath = destructionNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                                Appearance = destructionNode.MeshAppearance,
                                Scale = nodeDataEntry.Scale,
                            }
                        };
                        break;
                    case DestructibleMeshTreatment.StaticMesh:
                        spawnabledestructionMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(destructionNode),
                            Spawnable = new Mesh()
                            {
                                ResourcePath = destructionNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                                Appearance = destructionNode.MeshAppearance,
                                Scale = nodeDataEntry.Scale,
                            }
                        };
                        break;
                    default:
                        throw new NotImplementedException($"Destructible Mesh Treatment {config.DestructibleMeshTreatment} is not implemented.");
                }
                PopulateSpawnable(ref spawnabledestructionMesh, nodeDataEntry);
                spawnableElements.Add(spawnabledestructionMesh);
                break;
            case worldDynamicMeshNode dynamicMeshNode:
                if ((string?)dynamicMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;
                
                HandleEmbeddedResourceWarning(dynamicMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);

                SpawnableElement spawnabledynamicMesh;
                switch (config.DestructibleMeshTreatment)
                {
                    case DestructibleMeshTreatment.DynamicMesh:
                        spawnabledynamicMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(dynamicMeshNode),
                            Spawnable = new DynamicMesh
                            {
                                StartAsleep = dynamicMeshNode.StartAsleep,
                            }
                        };
                        break;
                    case DestructibleMeshTreatment.StaticMesh:
                        spawnabledynamicMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(dynamicMeshNode),
                            Spawnable = new Mesh()
                        };
                        break;
                    default:
                        throw new NotImplementedException($"Destructible Mesh Treatment {config.DestructibleMeshTreatment} is not implemented.");
                }
                
                PopulateBaseMesh(ref spawnabledynamicMesh, dynamicMeshNode, nodeDataEntry);
                spawnableElements.Add(spawnabledynamicMesh);
                break;
            case worldEffectNode effectNode:
                if ((string?)effectNode.Effect.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(effectNode.Effect.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableEffect = new SpawnableElement
                {
                    Name = GetSpawnableName(effectNode),
                    Spawnable = new Effect
                    {
                        ResourcePath = effectNode.Effect.DepotPath.GetResolvedText() ?? string.Empty
                    }
                };
                PopulateSpawnable(ref spawnableEffect, nodeDataEntry);
                spawnableElements.Add(spawnableEffect);
                break;
            case worldStaticParticleNode particleNode:
                if ((string?)particleNode.ParticleSystem.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(particleNode.ParticleSystem.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableParticle = new SpawnableElement
                {
                    Name = GetSpawnableName(particleNode),
                    Spawnable = new Particle
                    {
                        ResourcePath = particleNode.ParticleSystem.DepotPath.GetResolvedText() ?? string.Empty,
                        EmissionRate = particleNode.EmissionRate
                    }
                };
                PopulateSpawnable(ref spawnableParticle, nodeDataEntry);
                spawnableElements.Add(spawnableParticle);
                break;
            case worldBendedMeshNode bendedMeshNode:
                if ((string?)bendedMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(bendedMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableBendedMesh = new SpawnableElement
                {
                    Name = GetSpawnableName(bendedMeshNode),
                    Spawnable = new Mesh
                    {
                        Scale = nodeDataEntry.Scale,

                        CastLocalShadows = bendedMeshNode.CastLocalShadows,
                        CastShadows = bendedMeshNode.CastShadows,

                        ResourcePath = bendedMeshNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                        Appearance = bendedMeshNode.MeshAppearance,
                    }
                };
                PopulateSpawnable(ref spawnableBendedMesh, nodeDataEntry);
                spawnableElements.Add(spawnableBendedMesh);
                break;
            case worldStaticDecalNode decalNode:
                if ((string?)decalNode.Material.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(decalNode.Material.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableDecalNode = new SpawnableElement
                {
                    Name = GetSpawnableName(decalNode),
                    Spawnable = new Decal
                    {
                        ResourcePath = decalNode.Material.DepotPath.GetResolvedText() ?? string.Empty,
                        Alpha = decalNode.Alpha,
                        AutoHideDistance = decalNode.AutoHideDistance,
                        HorizontalFlip = decalNode.HorizontalFlip,
                        VerticalFlip = decalNode.VerticalFlip,
                        Scale = nodeDataEntry.Scale
                    }
                };
                PopulateSpawnable(ref spawnableDecalNode, nodeDataEntry);
                spawnableElements.Add(spawnableDecalNode);
                break;
            case worldTerrainMeshNode terrainMeshNode:
                if ((string?)terrainMeshNode.MeshRef.DepotPath is null)
                    return spawnableElements;
                
                HandleEmbeddedResourceWarning(terrainMeshNode.MeshRef.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableTerrainMeshNode = new SpawnableElement
                {
                    Name = GetSpawnableName(terrainMeshNode),
                    Spawnable = new Mesh
                    {
                        Scale = nodeDataEntry.Scale,
                        ResourcePath = terrainMeshNode.MeshRef.DepotPath.GetResolvedText() ?? string.Empty
                    }
                };
                
                PopulateSpawnable(ref spawnableTerrainMeshNode, nodeDataEntry);
                spawnableElements.Add(spawnableTerrainMeshNode);
                break;
            case worldWaterPatchNode waterPatchNode:
                if ((string?)waterPatchNode.Mesh.DepotPath is null)
                    return spawnableElements;
                
                HandleEmbeddedResourceWarning(waterPatchNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableWaterPatchNode = new SpawnableElement
                {
                    Name = GetSpawnableName(waterPatchNode),
                    Spawnable = new WaterPatch
                    {
                        Depth = waterPatchNode.Depth
                    }
                };
                PopulateBaseMesh(ref spawnableWaterPatchNode, waterPatchNode, nodeDataEntry);
                spawnableElements.Add(spawnableWaterPatchNode);
                break;
            case worldClothMeshNode clothMeshNode:
                if ((string?)clothMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;
                
                HandleEmbeddedResourceWarning(clothMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableClothMeshNode = new SpawnableElement
                {
                    Name = GetSpawnableName(clothMeshNode),
                    Spawnable = new ClothMesh
                    {
                        AffectedByWind = clothMeshNode.AffectedByWind
                    }
                };
            
                PopulateBaseMesh(ref spawnableClothMeshNode, clothMeshNode, nodeDataEntry);
                spawnableElements.Add(spawnableClothMeshNode);
                break;
            case worldRotatingMeshNode rotatingMeshNode:
                if ((string?)rotatingMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(rotatingMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableRotatingMeshNode = new SpawnableElement
                {
                    Name = GetSpawnableName(rotatingMeshNode),
                    Spawnable = new RotatingMesh
                    {
                        Duration = rotatingMeshNode.FullRotationTime,
                        Axis = rotatingMeshNode.RotationAxis,
                        Reverse = rotatingMeshNode.ReverseDirection
                    }
                };
                
                PopulateBaseMesh(ref spawnableRotatingMeshNode, rotatingMeshNode, nodeDataEntry);
                spawnableElements.Add(spawnableRotatingMeshNode);
                break;
            case V2310.worldInstancedMeshNode instancedMeshNode:
                if ((string?)instancedMeshNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(instancedMeshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                worldSector ??= GetSector(sectorPath);
                if (worldSector == null)
                    return spawnableElements;
                var instancedMeshNodeDataEntry = worldSector.NodeData[remNode.Index];
                for (var i = 0; i < instancedMeshNodeDataEntry.Transforms.Length; i++)
                {
                    if (remNode.ActorDeletions.Count != 0 && !remNode.ActorDeletions.Contains(i))
                        continue;

                    var transform = instancedMeshNodeDataEntry.Transforms[i];

                    spawnableElements.Add(new SpawnableElement
                    {
                        Name = GetSpawnableName(instancedMeshNode),
                        Spawnable = new Mesh
                        {
                            Position = new Vector4(transform.Position, 1),
                            EulerRotation = transform.Rotation,
                            Scale = transform.Scale,
                    
                            CastLocalShadows = instancedMeshNode.CastLocalShadows,
                            CastShadows = instancedMeshNode.CastShadows,
                    
                            PrimaryRange = nodeDataEntry.StreamingDistance,
                            SecondaryRange = nodeDataEntry.SecondaryRefPointDistance,
                    
                            ResourcePath = instancedMeshNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                            Appearance = instancedMeshNode.MeshAppearance,
                        }
                    });
                }
                break;
            case worldCookedMeshNode cookedMeshNode:
                switch (cookedMeshNode.Buffer.Data)
                {
                    case worldCookedStaticMeshNodeBuffer staticMeshBuffer:
                    {
                        if (!TryGetCookedInnerIndex(nodeDataEntry, out var innerIndex) ||
                            innerIndex >= staticMeshBuffer.InnerNodes.Count)
                        {
                            Warn($"{cookedMeshNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                            break;
                        }

                        var innerNode = staticMeshBuffer.InnerNodes[innerIndex];
                        var spawnableCookedMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(cookedMeshNode.DebugName.GetResolvedText(),
                                innerNode.Mesh.DepotPath.GetString()),
                            Spawnable = new Mesh()
                        };

                        PopulateCookedMesh(ref spawnableCookedMesh, innerNode, nodeDataEntry);
                        spawnableElements.Add(spawnableCookedMesh);
                        break;
                    }
                    case worldCookedGenericProxyMeshNode_Buffer genericProxyMeshBuffer:
                    {
                        if (!TryGetCookedInnerIndex(nodeDataEntry, out var innerIndex) ||
                            innerIndex >= genericProxyMeshBuffer.InnerNodes.Count)
                        {
                            Warn($"{cookedMeshNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                            break;
                        }

                        var innerNode = genericProxyMeshBuffer.InnerNodes[innerIndex];
                        var spawnableCookedProxyMesh = new SpawnableElement
                        {
                            Name = GetSpawnableName(cookedMeshNode.DebugName.GetResolvedText(),
                                innerNode.Mesh.DepotPath.GetString()),
                            Spawnable = new ProxyMesh
                            {
                                NearAutoHideDistance = innerNode.NearAutoHideDistance
                            }
                        };

                        PopulateCookedMesh(ref spawnableCookedProxyMesh, innerNode, nodeDataEntry);
                        spawnableElements.Add(spawnableCookedProxyMesh);
                        break;
                    }
                    default:
                        Warn($"{cookedMeshNode.GetType().Name} has an unsupported buffer type ({cookedMeshNode.Buffer.Data?.GetType().Name ?? "null"}). Skipping...");
                        break;
                }
                break;
            case worldCookedBendedMeshNode cookedBendedMeshNode:
                if (cookedBendedMeshNode.Buffer.Data is not worldCookedBendedMeshNodeBuffer bendedMeshBuffer)
                {
                    Warn($"{cookedBendedMeshNode.GetType().Name} has an unsupported buffer type ({cookedBendedMeshNode.Buffer.Data?.GetType().Name ?? "null"}). Skipping...");
                    break;
                }

                if (!TryGetCookedInnerIndex(nodeDataEntry, out var bendedInnerIndex) ||
                    bendedInnerIndex >= bendedMeshBuffer.InnerNodes.Count)
                {
                    Warn($"{cookedBendedMeshNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                    break;
                }

                var bendedInnerNode = bendedMeshBuffer.InnerNodes[bendedInnerIndex];
                var spawnableCookedBendedMesh = new SpawnableElement
                {
                    Name = GetSpawnableName(cookedBendedMeshNode.DebugName.GetResolvedText(),
                        bendedInnerNode.Mesh.DepotPath.GetString()),
                    Spawnable = new Mesh()
                };

                PopulateCookedBendedMesh(ref spawnableCookedBendedMesh, bendedInnerNode, nodeDataEntry);
                spawnableElements.Add(spawnableCookedBendedMesh);
                break;
            case worldCookedStaticDecalNode cookedStaticDecalNode:
                if (cookedStaticDecalNode.Buffer.Data is not worldCookedStaticDecalNodeBuffer staticDecalNodeBuffer)
                {
                    Warn($"{cookedStaticDecalNode.GetType().Name} has an unsupported buffer type ({cookedStaticDecalNode.Buffer.Data?.GetType().Name ?? "null"}). Skipping...");
                    break;
                }

                if (!TryGetCookedInnerIndex(nodeDataEntry, out var decalInnerIndex) ||
                    decalInnerIndex >= staticDecalNodeBuffer.InnerNodes.Count)
                {
                    Warn($"{cookedStaticDecalNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                    break;
                }

                var decalInnerNode = staticDecalNodeBuffer.InnerNodes[decalInnerIndex];
                var decalFlags = (WEnums.CookedStaticDecalNodeEntryData_EMiscFlags)decalInnerNode.Flags;
                var spawnableCookedDecal = new SpawnableElement
                {
                    Name = GetSpawnableName(cookedStaticDecalNode.DebugName.GetResolvedText(),
                        decalInnerNode.Material.DepotPath.GetString()),
                    Spawnable = new Decal
                    {
                        ResourcePath = decalInnerNode.Material.DepotPath.GetResolvedText() ?? string.Empty,
                        Alpha = decalInnerNode.Alpha,
                        AutoHideDistance = decalInnerNode.AutoHideDistance,
                        HorizontalFlip = decalFlags.HasFlag(WEnums.CookedStaticDecalNodeEntryData_EMiscFlags.HorizontalFlip),
                        VerticalFlip = decalFlags.HasFlag(WEnums.CookedStaticDecalNodeEntryData_EMiscFlags.VerticalFlip),
                        Scale = nodeDataEntry.Scale
                    }
                };

                PopulateSpawnable(ref spawnableCookedDecal, nodeDataEntry);
                spawnableElements.Add(spawnableCookedDecal);
                break;
            case worldInstancedMeshNode cookedInstancedMeshNode:
                if (cookedInstancedMeshNode.Buffer.Data is not worldInstancedMeshNodeBuffer instancedMeshNodeBuffer)
                {
                    Warn($"{cookedInstancedMeshNode.GetType().Name} has an unsupported buffer type ({cookedInstancedMeshNode.Buffer.Data?.GetType().Name ?? "null"}). Skipping...");
                    break;
                }

                if (cookedInstancedMeshNode.CookedWorldTransformsBuffer.Buffer.Data is not WorldTransformsBuffer worldTransformsBuffer)
                {
                    Warn($"{cookedInstancedMeshNode.GetType().Name} has an unsupported world transforms buffer. Skipping...");
                    break;
                }

                if (!TryGetCookedInnerIndex(nodeDataEntry, out var instancedInnerIndex) ||
                    instancedInnerIndex >= instancedMeshNodeBuffer.InnerNodes.Count ||
                    instancedInnerIndex >= instancedMeshNodeBuffer.TransformRanges.Count)
                {
                    Warn($"{cookedInstancedMeshNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                    break;
                }

                var instancedInnerNode = instancedMeshNodeBuffer.InnerNodes[instancedInnerIndex];
                var transformRange = instancedMeshNodeBuffer.TransformRanges[instancedInnerIndex];
                var transformStartIndex = (int)(ushort)transformRange.TransformIndex;
                var transformCount = (int)(ushort)transformRange.TransformCount;
                for (var i = 0; i < transformCount; i++)
                {
                    if (remNode.ActorDeletions.Count != 0 && !remNode.ActorDeletions.Contains(i))
                        continue;

                    var transformIndex = transformStartIndex + i;
                    if (transformIndex < 0 || transformIndex >= worldTransformsBuffer.Transforms.Count)
                    {
                        Warn($"{cookedInstancedMeshNode.GetType().Name} at node {remNode.Index} has an invalid transform index {transformIndex}. Skipping...");
                        break;
                    }

                    var renderProxyTransform = worldTransformsBuffer.Transforms[transformIndex];
                    spawnableElements.Add(new SpawnableElement
                    {
                        Name = GetSpawnableName(cookedInstancedMeshNode.DebugName.GetResolvedText(),
                            instancedInnerNode.Mesh.DepotPath.GetString()),
                        Spawnable = new Mesh
                        {
                            Position = new Vector4(renderProxyTransform.Transform.Position.ToSDXV3(), 1),
                            EulerRotation = renderProxyTransform.Transform.Orientation,
                            Scale = renderProxyTransform.Scale,

                            CastLocalShadows = instancedInnerNode.CastLocalShadows,
                            CastShadows = instancedInnerNode.CastShadows,

                            PrimaryRange = nodeDataEntry.StreamingDistance,
                            SecondaryRange = nodeDataEntry.SecondaryRefPointDistance,

                            ResourcePath = instancedInnerNode.Mesh.DepotPath.GetResolvedText() ?? string.Empty,
                            Appearance = instancedInnerNode.MeshAppearance,
                        }
                    });
                }
                break;
            case worldCookedCollisionNode cookedCollisionNode:
                if (cookedCollisionNode.Buffer.Data is not worldCookedCollisionInfoBuffer cookedCollisionInfoBuffer)
                {
                    Warn($"{cookedCollisionNode.GetType().Name} has an unsupported collision info buffer. Skipping...");
                    break;
                }

                if (cookedCollisionNode.CompiledData.Buffer.Data is not worldCookedCollisionNodeBuffer cookedCollisionNodeBuffer)
                {
                    Warn($"{cookedCollisionNode.GetType().Name} has an unsupported compiled collision buffer. Skipping...");
                    break;
                }

                if (cookedCollisionInfoBuffer.CollisionNodeInfos.Count != cookedCollisionNodeBuffer.CollisionNodes.Count)
                {
                    Warn($"{cookedCollisionNode.GetType().Name} has mismatched collision info and collision node counts. Skipping...");
                    break;
                }

                if (!TryGetCookedInnerIndex(nodeDataEntry, out var collisionInnerIndex) ||
                    collisionInnerIndex >= cookedCollisionInfoBuffer.CollisionNodeInfos.Count)
                {
                    Warn($"{cookedCollisionNode.GetType().Name} at node {remNode.Index} has an invalid cooked instance index. Skipping...");
                    break;
                }

                AddCookedCollisionSpawnables(
                    spawnableElements,
                    remNode,
                    cookedCollisionNode,
                    cookedCollisionInfoBuffer.CollisionNodeInfos[collisionInnerIndex],
                    cookedCollisionNodeBuffer.CollisionNodes[collisionInnerIndex],
                    collisionInnerIndex,
                    nodeDataEntry);
                break;
            case worldCookedAcousticSectorNode cookedAcousticSectorNode:
                Warn($"{cookedAcousticSectorNode.GetType().Name} is not supported by World Builder. Skipping...");
                break;
            case worldPrefabProxyMeshNode prefabProxyMeshNode:
                var spawnablePrefabProxyMeshNode = new SpawnableElement
                {
                    Name = GetSpawnableName(prefabProxyMeshNode),
                    Spawnable = new ProxyMesh()
                    {
                        NearAutoHideDistance = prefabProxyMeshNode.NearAutoHideDistance
                    }
                };
                
                PopulateBaseMesh(ref spawnablePrefabProxyMeshNode, prefabProxyMeshNode, nodeDataEntry);
                spawnableElements.Add(spawnablePrefabProxyMeshNode);
                break;
            case worldMeshNode meshNode:
                if ((string?)meshNode.Mesh.DepotPath is null)
                    return spawnableElements;

                HandleEmbeddedResourceWarning(meshNode.Mesh.DepotPath, sectorPath, ref sectorCR2W);
                
                var spawnableMeshNode = new SpawnableElement
                {
                    Name = GetSpawnableName(meshNode),
                    Spawnable = new Mesh()
                };
                
                PopulateBaseMesh(ref spawnableMeshNode, meshNode, nodeDataEntry);
                
                spawnableElements.Add(spawnableMeshNode);
                break;
            case worldCollisionNode collisionNode:
                if (collisionNode.CompiledData.Data is not CollisionBuffer cb)
                {
                    Warn("Collision node buffer is not CollisionBuffer. Skipping...");
                    break;
                }

                var ai = 0;
                foreach (var actor in cb.Actors)
                {
                    if (!remNode?.ActorDeletions?.Contains(ai++) ?? true)
                        continue;
                    
                    foreach (var shape in actor.Shapes)
                    {
                        switch (shape)
                        {
                            case CollisionShapeMesh csm:
                                
                                var csmSpawnable = new SpawnableElement()
                                {
                                    Name =
                                        $"{collisionNode.DebugName} {cb.Actors.IndexOf(actor)} {actor.Shapes.IndexOf(shape)} {GetShapeTypeID(csm.ShapeType)}",
                                    Spawnable = new MeshCollision()
                                    {
                                        SectorHash = collisionNode.SectorHash.ToString(),
                                        ShapeHash = csm.Hash.ToString(),
                                        MeshType = GetShapeTypeID(csm.ShapeType),
                                        
                                        Material = GetMaterialIndex(shape),
                                        Preset = GetPresetIndex(shape)
                                    }
                                };
                                
                                PopulateSpawnable(ref csmSpawnable, nodeDataEntry, actor, csm);
                                spawnableElements.Add(csmSpawnable);
                                break;
                            case CollisionShapeSimple css:
                                var cssSpawnable = new SpawnableElement()
                                {
                                    Name =
                                        $"{collisionNode.DebugName} {cb.Actors.IndexOf(actor)} {actor.Shapes.IndexOf(shape)} {GetShapeTypeID(css.ShapeType)}",
                                    Spawnable = new Collision()
                                    {
                                        Material = GetMaterialIndex(shape),
                                        Preset = GetPresetIndex(shape)
                                    }
                                };
                                
                                PopulateSpawnable(ref cssSpawnable, nodeDataEntry, actor, css);
                                
                                var col = (cssSpawnable.Spawnable as Collision)!;
                                
                                switch (css.ShapeType.GetEnumValue())
                                {
                                    case WEnums.physicsShapeType.Box:
                                        col.Shape = 0;
                                        break;
                                    case WEnums.physicsShapeType.Capsule:
                                        col.Shape = 1;
                                        col.Scale.z = col.Scale.y;
                                        col.Scale.y = col.Scale.x;
                                        break;
                                    case WEnums.physicsShapeType.Sphere:
                                        col.Shape = 2;
                                        col.Scale.y = col.Scale.x;
                                        col.Scale.z = col.Scale.x;
                                        break;
                                }
                                
                                spawnableElements.Add(cssSpawnable);
                                break;
                            default:
                                Warn($"Collision shape {shape.GetType()} is not supported. Skipping...");
                                break;
                        }
                    }
                }
                break;
            default:
                var nodeTypeString = node?.GetType().ToString() ?? "";
                if (!_warnedTypes.Contains(nodeTypeString))
                {
                    Warn($"{nodeTypeString} is not a supported node type. Skipping...");
                    _warnedTypes.Add(nodeTypeString);
                }
                break;
        }
        return spawnableElements;
    }

    private int GetMaterialIndex(CollisionShape shape) => GetMaterialIndex(
        shape.Materials.Count != 0 ? shape.Materials[0].GetResolvedText() : null,
        shape.Materials.Count != 0 ? shape.Materials[0].GetRedHash().ToString() : null,
        shape.GetType().ToString());

    private int GetPresetIndex(CollisionShape shape) => GetPresetIndex(
        shape.Preset.GetResolvedText(),
        shape.Preset.GetRedHash().ToString(),
        shape.GetType().ToString());

    private int GetMaterialIndex(string? material, string? hash, string shapeType)
    {
        var matIndex = material != null ? Array.IndexOf(CollisionGenerics.Materials, material) : -1;

        if (matIndex != -1) return matIndex;
        Warn($"Failed to resolve material {material} (Hash: {hash}) for collision shape {shapeType}. Using default.");

        return 1;
    }

    private int GetPresetIndex(string? preset, string? hash, string shapeType)
    {
        var presIndex = preset != null ? Array.IndexOf(CollisionGenerics.Presets, preset) : -1;

        if (presIndex != -1) return presIndex;
        Warn($"Failed to resolve preset {preset} (Hash: {hash}) for collision shape {shapeType}. Using default.");

        return 33;
    }

    private VSSector? GetSector(string sectorPath)
    {
        var sectorResult = _gfs.GetResource<VSSector>(sectorPath);
        if (sectorResult.Status == ResultStatus.Error || sectorResult.Data == null)
        {
            Warn($"Failed to get sector {sectorPath}: {sectorResult.Message}");
            return null;
        }

        if (!string.IsNullOrEmpty(sectorResult.Message))
            Warn(sectorResult.Message);

        return sectorResult.Data;
    }

    private void Warn(string message) => _messages.Add(message);
    
    private static string GetShapeTypeID(CEnum<WEnums.physicsShapeType> shapeType) => shapeType.GetEnumValue() switch
    {
        WEnums.physicsShapeType.TriangleMesh => "BV4TriangleMesh",
        _ => shapeType.ToEnumString()
    };

    private static WEnums.physicsShapeType GetShapeType(PhysicsGeometryBaseData shapeData) => shapeData switch
    {
        PhysicsGeometryBoxData => WEnums.physicsShapeType.Box,
        PhysicsGeometrySphereData => WEnums.physicsShapeType.Sphere,
        PhysicsGeometryCapsuleData => WEnums.physicsShapeType.Capsule,
        PhysicsGeometryConvexMeshData => WEnums.physicsShapeType.ConvexMesh,
        PhysicsGeometryTriangleMeshData => WEnums.physicsShapeType.TriangleMesh,
        _ => WEnums.physicsShapeType.Invalid
    };

    private static string GetShapeTypeID(PhysicsGeometryBaseData shapeData)
    {
        var shapeType = GetShapeType(shapeData);
        return shapeType == WEnums.physicsShapeType.TriangleMesh ? "BV4TriangleMesh" : shapeType.ToString();
    }

    private static void ApplyCollisionShapeType(Collision col, WEnums.physicsShapeType shapeType)
    {
        switch (shapeType)
        {
            case WEnums.physicsShapeType.Box:
                col.Shape = 0;
                break;
            case WEnums.physicsShapeType.Capsule:
                col.Shape = 1;
                col.Scale.z = col.Scale.y;
                col.Scale.y = col.Scale.x;
                break;
            case WEnums.physicsShapeType.Sphere:
                col.Shape = 2;
                col.Scale.y = col.Scale.x;
                col.Scale.z = col.Scale.x;
                break;
        }
    }

    private static bool TryGetCookedInnerIndex(ICompiledNodeInstanceSetupInfo nodeDataEntry, out int innerIndex)
    {
        if (nodeDataEntry is worldCompiledNodeInstanceSetupInfo { InstanceIndex: var instanceIndex } &&
            (uint)instanceIndex != uint.MaxValue)
        {
            innerIndex = (int)(uint)instanceIndex;
            return true;
        }

        innerIndex = -1;
        return false;
    }
    
    private static Dictionary<string, JObject> GetInstanceDataChanges(worldEntityNode entityNode)
    {
        var outDict = new Dictionary<string, JObject>();
        if (entityNode.InstanceData?.Chunk?.Buffer.Data is not RedPackage instanceData)
            return outDict;

        foreach (var kvp in instanceData.ChunkDictionary)
        {
            var instanceDataChanges = CleanInstanceDataChanges(kvp.Key);
            if (instanceDataChanges == null)
                continue;
            outDict.Add(kvp.Value.ToString(), instanceDataChanges);
        }
        
        return outDict;
    }

    private static JObject? CleanInstanceDataChanges(IRedType sparseValue)
    {
        var type = sparseValue.GetType();
        var defaultInstance = Activator.CreateInstance(type);
        var defaultInstanceJObject = JsonConvert.DeserializeObject<JObject>(RedJsonSerializer.Serialize(defaultInstance));

        var redSerializedJObject = JsonConvert.DeserializeObject<JObject>(RedJsonSerializer.Serialize(sparseValue));
        var outSerialized = new JObject();

        foreach (var prop in defaultInstanceJObject.Properties())
        {
            var matchingProp = redSerializedJObject.Properties().FirstOrDefault(x => x.Name == prop.Name);
            if (matchingProp == null)
                continue;
            
            if (!JToken.DeepEquals(prop.Value, matchingProp.Value))
                outSerialized.Add(prop.Name, matchingProp.Value);
        }
        return outSerialized.Properties().Any() ? outSerialized : null;
    }
    
    private static void PopulateBaseMesh(ref SpawnableElement se, worldMeshNode meshNode, ICompiledNodeInstanceSetupInfo nodeDataEntry)
    {
        var mesh = (Mesh)se.Spawnable;
        mesh.Scale = nodeDataEntry.Scale;

        mesh.CastLocalShadows = meshNode.CastLocalShadows;
        mesh.CastRayTracedLocalShadows = meshNode.CastRayTracedLocalShadows;
        mesh.CastRayTracedGlobalShadows = meshNode.CastRayTracedGlobalShadows;
        mesh.CastShadows = meshNode.CastShadows;

        mesh.WindImpulseEnabled = meshNode.WindImpulseEnabled;
        
        se.Spawnable.ResourcePath = meshNode.Mesh.DepotPath;
        se.Spawnable.Appearance = meshNode.MeshAppearance;
        
        PopulateSpawnable(ref se,nodeDataEntry);
    }

    private static void PopulateCookedMesh(ref SpawnableElement se, worldCookedMeshInnerNode innerNode,
        ICompiledNodeInstanceSetupInfo nodeDataEntry)
    {
        var mesh = (Mesh)se.Spawnable;
        mesh.Scale = nodeDataEntry.Scale;

        mesh.CastLocalShadows = innerNode.CastLocalShadows;
        mesh.CastRayTracedLocalShadows = innerNode.CastRayTracedLocalShadows;
        mesh.CastRayTracedGlobalShadows = innerNode.CastRayTracedGlobalShadows;
        mesh.CastShadows = innerNode.CastShadows;

        mesh.WindImpulseEnabled = innerNode.WindImpulseEnabled;

        se.Spawnable.ResourcePath = innerNode.Mesh.DepotPath;
        se.Spawnable.Appearance = innerNode.MeshAppearance;

        PopulateSpawnable(ref se, nodeDataEntry);
    }

    private static void PopulateCookedBendedMesh(ref SpawnableElement se, worldCookedBendedMeshInnerNode innerNode,
        ICompiledNodeInstanceSetupInfo nodeDataEntry)
    {
        var mesh = (Mesh)se.Spawnable;
        mesh.Scale = nodeDataEntry.Scale;

        mesh.CastLocalShadows = innerNode.CastLocalShadows;
        mesh.CastShadows = innerNode.CastShadows;

        se.Spawnable.ResourcePath = innerNode.Mesh.DepotPath;
        se.Spawnable.Appearance = innerNode.MeshAppearance;

        PopulateSpawnable(ref se, nodeDataEntry);
    }
    
    private static void PopulateSpawnable(ref SpawnableElement se, ICompiledNodeInstanceSetupInfo nodeDataEntry)
    {
        se.Spawnable.Position = nodeDataEntry.Transform.Position;
        se.Spawnable.EulerRotation = nodeDataEntry.Transform.Orientation;

        se.Spawnable.PrimaryRange = nodeDataEntry.StreamingDistance;
        se.Spawnable.SecondaryRange = nodeDataEntry.SecondaryRefPointDistance;
    }
    
    private static void PopulateSpawnable(ref SpawnableElement se, ICompiledNodeInstanceSetupInfo nde, CollisionActor ca, CollisionShapeSimple cs)
    {
        PopulateSpawnable(ref se, nde);
        
        if (se.Spawnable is not Collision col)
            return;

        ApplyCollisionTransform(
            col,
            cs.Position.ToSDXV3(),
            cs.Rotation.ToSDXQ(),
            FixedPointVector3Converter.PosBitsToVec3(ca.Position),
            ca.Orientation.ToSDXQ(),
            ca.Scale.ToSDXV3(),
            cs.Size.ToSDXV3());
    }
    
    private static void PopulateSpawnable(ref SpawnableElement se, ICompiledNodeInstanceSetupInfo nde, CollisionActor ca, CollisionShapeMesh cs)
    {
        PopulateSpawnable(ref se, nde);
        
        if (se.Spawnable is not MeshCollision col)
            return;

        ApplyMeshCollisionTransform(
            col,
            cs.Position.ToSDXV3(),
            cs.Rotation.ToSDXQ(),
            FixedPointVector3Converter.PosBitsToVec3(ca.Position),
            ca.Orientation.ToSDXQ(),
            ca.Scale.ToSDXV3());
    }

    private static void ApplyCollisionTransform(Collision col,
        SharpDX.Vector3 shapePosition, SharpDX.Quaternion shapeRotation,
        SharpDX.Vector3 actorPosition, SharpDX.Quaternion actorRotation, SharpDX.Vector3 actorScale,
        SharpDX.Vector3 shapeSize)
    {
        var shapeTransformMatrix = Matrix.Scaling(new SharpDX.Vector3(1, 1, 1)) *
                                   Matrix.RotationQuaternion(shapeRotation) *
                                   Matrix.Translation(shapePosition);

        var actorTransformMatrixWScale = Matrix.Scaling(actorScale) *
                                         Matrix.RotationQuaternion(actorRotation) *
                                         Matrix.Translation(actorPosition);

        var transformMatrixCombined = shapeTransformMatrix * actorTransformMatrixWScale;

        var result1 = new SharpDX.Vector3(shapeSize.X * 2f, 0.0f, 0.0f);
        var result2 = new SharpDX.Vector3(0.0f, shapeSize.Y * 2f, 0.0f);
        var result3 = new SharpDX.Vector3(0.0f, 0.0f, shapeSize.Z * 2f);
        SharpDX.Vector3.TransformNormal(ref result1, ref transformMatrixCombined, out result1);
        SharpDX.Vector3.TransformNormal(ref result2, ref transformMatrixCombined, out result2);
        SharpDX.Vector3.TransformNormal(ref result3, ref transformMatrixCombined, out result3);
        var scaledHalfExtends = new SharpDX.Vector3(result1.Length(), result2.Length(), result3.Length()) / 2;

        // rotation breaks when matrix is calculated with scaling
        var actorTransformMatrixNoScale = Matrix.Scaling(new SharpDX.Vector3(1, 1, 1)) *
                                          Matrix.RotationQuaternion(actorRotation) *
                                          Matrix.Translation(actorPosition);

        var transformMatrixNoScale = shapeTransformMatrix * actorTransformMatrixNoScale;

        col.Position = transformMatrixCombined.TranslationVector;
        col.EulerRotation = SharpDX.Quaternion.RotationMatrix(transformMatrixNoScale);
        col.Scale = scaledHalfExtends;
    }

    private static void ApplyMeshCollisionTransform(MeshCollision col,
        SharpDX.Vector3 shapePosition, SharpDX.Quaternion shapeRotation,
        SharpDX.Vector3 actorPosition, SharpDX.Quaternion actorRotation, SharpDX.Vector3 actorScale)
    {
        var shapeTransformMatrix = Matrix.Scaling(new SharpDX.Vector3(1, 1, 1)) *
                                   Matrix.RotationQuaternion(shapeRotation) *
                                   Matrix.Translation(shapePosition);

        var actorTransformMatrixWScale = Matrix.Scaling(actorScale) *
                                         Matrix.RotationQuaternion(actorRotation) *
                                         Matrix.Translation(actorPosition);

        var transformMatrixCombined = shapeTransformMatrix * actorTransformMatrixWScale;

        // rotation breaks when matrix is calculated with scaling
        var actorTransformMatrixNoScale = Matrix.Scaling(new SharpDX.Vector3(1, 1, 1)) *
                                          Matrix.RotationQuaternion(actorRotation) *
                                          Matrix.Translation(actorPosition);

        var transformMatrixNoScale = shapeTransformMatrix * actorTransformMatrixNoScale;

        col.Position = transformMatrixCombined.TranslationVector;
        col.EulerRotation = SharpDX.Quaternion.RotationMatrix(transformMatrixNoScale);
        col.Scale = actorScale;
    }

    private void AddCookedCollisionSpawnables(List<Element> spawnableElements, AxlRemovalNodeDeletion remNode,
        worldCookedCollisionNode collisionNode, worldCookedCollisionNodeInfo collisionInfo,
        worldCookedCollisionInnerNode innerNode, int innerIndex, ICompiledNodeInstanceSetupInfo nodeDataEntry)
    {
        for (var actorIndex = 0; actorIndex < innerNode.Actors.Count; actorIndex++)
        {
            if (remNode.ActorDeletions.Count != 0 && !remNode.ActorDeletions.Contains(actorIndex))
                continue;

            var actor = innerNode.Actors[actorIndex];
            var actorPosition = actor.Transform.Position.ToSDXV3();
            var actorRotation = actor.Transform.Orientation.ToSDXQ();
            var actorScale = GetCookedActorScale(innerNode, actor);

            for (var shapeOffset = 0; shapeOffset < actor.ShapeCount; shapeOffset++)
            {
                var appliedShapeIndex = (int)(ushort)actor.ShapeStartIndex + shapeOffset;
                if (!innerNode.ShapeIndices.IsInRange(appliedShapeIndex))
                {
                    Warn($"{collisionNode.GetType().Name} has an invalid shape index {appliedShapeIndex}. Skipping shape...");
                    continue;
                }

                var shapeListIndex = (int)(uint)innerNode.ShapeIndices[appliedShapeIndex];
                if (!innerNode.Shapes.IsInRange(shapeListIndex))
                {
                    Warn($"{collisionNode.GetType().Name} has an invalid shape reference {shapeListIndex}. Skipping shape...");
                    continue;
                }

                var shape = innerNode.Shapes[shapeListIndex];
                var shapePosition = GetCookedShapePosition(innerNode, shape);
                var shapeRotation = GetCookedShapeRotation(innerNode, shape);
                var shapeTypeID = GetShapeTypeID(shape.CollisionSourceKey);
                var material = GetCookedMaterialIndex(innerNode, shape);
                var preset = GetCookedPresetIndex(innerNode, shape);

                switch (shape.CollisionSourceKey)
                {
                    case IPhysicsGeometryHashData hashData:
                        var meshCollision = new MeshCollision
                        {
                            SectorHash = collisionInfo.SectorHash.ToString(),
                            ShapeHash = hashData.Hash.ToString(),
                            MeshType = shapeTypeID,
                            Material = material,
                            Preset = preset
                        };

                        ApplyMeshCollisionTransform(meshCollision, shapePosition, shapeRotation, actorPosition,
                            actorRotation, actorScale);

                        spawnableElements.Add(new SpawnableElement
                        {
                            Name = $"{collisionNode.DebugName} {innerIndex} {actorIndex} {shapeOffset} {shapeTypeID}",
                            Spawnable = meshCollision
                        });
                        break;
                    case IPhysicsGeometrySizeData sizeData:
                        var collision = new Collision
                        {
                            Material = material,
                            Preset = preset
                        };

                        ApplyCollisionTransform(collision, shapePosition, shapeRotation, actorPosition, actorRotation,
                            actorScale, sizeData.Size.ToSDXV3());
                        ApplyCollisionShapeType(collision, GetShapeType(shape.CollisionSourceKey));

                        spawnableElements.Add(new SpawnableElement
                        {
                            Name = $"{collisionNode.DebugName} {innerIndex} {actorIndex} {shapeOffset} {shapeTypeID}",
                            Spawnable = collision
                        });
                        break;
                    default:
                        Warn($"Collision shape {shape.CollisionSourceKey.GetType()} is not supported. Skipping...");
                        break;
                }
            }
        }
    }

    private static SharpDX.Vector3 GetCookedActorScale(worldCookedCollisionInnerNode innerNode,
        worldCookedCollisionActor actor)
    {
        var scaleIndex = (int)(short)actor.ScaleIndex;
        if (scaleIndex >= 0 && scaleIndex < innerNode.Scales.Count)
            return innerNode.Scales[scaleIndex].ToSDXV3();

        return new SharpDX.Vector3(1, 1, 1);
    }

    private static SharpDX.Vector3 GetCookedShapePosition(worldCookedCollisionInnerNode innerNode,
        worldCookedCollisionShape shape)
    {
        var positionIndex = (int)(short)shape.ShapePositionIndex;
        if (positionIndex >= 0 && positionIndex < innerNode.ShapePositions.Count)
            return innerNode.ShapePositions[positionIndex].ToSDXV3();

        return SharpDX.Vector3.Zero;
    }

    private static SharpDX.Quaternion GetCookedShapeRotation(worldCookedCollisionInnerNode innerNode,
        worldCookedCollisionShape shape)
    {
        var rotationIndex = (int)(short)shape.ShapeRotationIndex;
        if (rotationIndex >= 0 && rotationIndex < innerNode.ShapeRotations.Count)
            return innerNode.ShapeRotations[rotationIndex].ToSDXQ();

        return SharpDX.Quaternion.Identity;
    }

    private int GetCookedMaterialIndex(worldCookedCollisionInnerNode innerNode, worldCookedCollisionShape shape)
    {
        string? material = null;
        string? hash = null;

        var materialIndex = (int)(ushort)shape.Index;
        if (shape.MaterialCount <= 0 || materialIndex < 0 || materialIndex >= innerNode.MaterialIndices.Count)
            return GetMaterialIndex(material, hash, shape.CollisionSourceKey.GetType().Name);
        var resolvedIndex = (int)(byte)innerNode.MaterialIndices[materialIndex];
        if (!innerNode.Materials.IsInRange(resolvedIndex))
            return GetMaterialIndex(material, hash, shape.CollisionSourceKey.GetType().Name);
        var materialName = innerNode.Materials[resolvedIndex];
        material = materialName.GetResolvedText();
        hash = materialName.GetRedHash().ToString();

        return GetMaterialIndex(material, hash, shape.CollisionSourceKey.GetType().Name);
    }

    private int GetCookedPresetIndex(worldCookedCollisionInnerNode innerNode, worldCookedCollisionShape shape)
    {
        string? preset = null;
        string? hash = null;

        var presetIndex = (int)(byte)shape.ShapePresetIndex;
        if (presetIndex >= 0 && presetIndex < innerNode.Presets.Count)
        {
            var presetName = innerNode.Presets[presetIndex];
            preset = presetName.GetResolvedText();
            hash = presetName.GetRedHash().ToString();
        }

        return GetPresetIndex(preset, hash, shape.CollisionSourceKey.GetType().Name);
    }

    private static string GetSpawnableName(string? debugName, string? resourcePath)
    {
        var name = $"{debugName} {resourcePath}".Trim();
        return string.IsNullOrEmpty(name) ? "Generated by VS2077" : name;
    }

    private static string GetSpawnableName(worldNode node)
    {
        var name = node switch
        {
            worldFoliageNode foliageNode => $"{foliageNode.DebugName} {foliageNode.Mesh.DepotPath.GetString()}",
            worldInstancedDestructibleMeshNode instancedDestructibleMeshNode => $"{instancedDestructibleMeshNode.DebugName} {instancedDestructibleMeshNode.Mesh.DepotPath.GetString()}",
            worldPhysicalDestructionNode destructionNode => $"{destructionNode.DebugName} {destructionNode.Mesh.DepotPath.GetString()}",
            worldDynamicMeshNode dynamicMeshNode => $"{dynamicMeshNode.DebugName} {dynamicMeshNode.Mesh.DepotPath.GetString()}",
            worldEffectNode effectNode => $"{effectNode.DebugName} {effectNode.Effect.DepotPath.GetString()}",
            worldStaticParticleNode particleNode => $"{particleNode.DebugName} {particleNode.ParticleSystem.DepotPath.GetString()}",
            worldBendedMeshNode bendedMeshNode => $"{bendedMeshNode.DebugName} {bendedMeshNode.Mesh.DepotPath.GetString()}",
            worldStaticDecalNode decalNode => $"{decalNode.DebugName} {decalNode.Material.DepotPath.GetString()}",
            worldTerrainMeshNode terrainMeshNode => $"{terrainMeshNode.DebugName} {terrainMeshNode.MeshRef.DepotPath.GetString()}",
            worldWaterPatchNode waterPatchNode => $"{waterPatchNode.DebugName} {waterPatchNode.Mesh.DepotPath.GetString()}",
            worldEntityNode entityNode => $"{entityNode.DebugName} {entityNode.EntityTemplate.DepotPath.GetString()}",
            V2310.worldInstancedMeshNode instancedMeshNode => $"{instancedMeshNode.DebugName} {instancedMeshNode.Mesh.DepotPath.GetString()}",
            worldMeshNode meshNode => $"{meshNode.DebugName} {meshNode.Mesh.DepotPath.GetString()}",
            _ => node.DebugName.ToString()
        };
        
        return string.IsNullOrEmpty(name) ? "Generated by VS2077" : name;
    }

    private void HandleEmbeddedResourceWarning(ResourcePath resourcePath, string sectorPath, ref CR2WFile sector)
    {
        var resourcePathText = resourcePath.GetResolvedText() ?? string.Empty;
        if (sector.EmbeddedFiles.All(f => f.FileName != resourcePathText))
            return;

        if (_embeddedResourcePaths.TryGetValue(sectorPath, out var embeddedResourcePaths))
        {
            if (embeddedResourcePaths.Contains(resourcePathText))
                return;
            
            embeddedResourcePaths.Add(resourcePathText);
        }
        else
        {
            _embeddedResourcePaths.Add(sectorPath, new List<string> { resourcePathText });
        }
    }
}
