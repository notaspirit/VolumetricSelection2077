using MessagePack;
using SharpDX;
using VolumetricSelection2077.Core.Models;

namespace VolumetricSelection2077.Tests.MessagePack;

public class FormatterTests
{
    [Fact]
    public void Vector3_RoundTrips()
    {
        var value = new Vector3(1.5f, -2.25f, 3f);

        var result = MessagePackSerializer.Deserialize<Vector3>(MessagePackSerializer.Serialize(value));

        Assert.Equal(value, result);
    }

    [Fact]
    public void BoundingBox_RoundTrips()
    {
        var value = new BoundingBox(new Vector3(-1, -2, -3), new Vector3(1, 2, 3));

        var result = MessagePackSerializer.Deserialize<BoundingBox>(MessagePackSerializer.Serialize(value));

        Assert.Equal(value.Minimum, result.Minimum);
        Assert.Equal(value.Maximum, result.Maximum);
    }

    [Fact]
    public void Quaternion_RoundTrips()
    {
        var value = new Quaternion(0.1f, 0.2f, 0.3f, 0.4f);

        var result = MessagePackSerializer.Deserialize<Quaternion>(MessagePackSerializer.Serialize(value));

        Assert.Equal(value, result);
    }

    [Fact]
    public void Plane_RoundTrips()
    {
        var value = new Plane(1, 2, 3, 4);

        var result = MessagePackSerializer.Deserialize<Plane>(MessagePackSerializer.Serialize(value));

        Assert.Equal(value.Normal, result.Normal);
        Assert.Equal(value.D, result.D);
    }

    [Fact]
    public void VSMesh_RoundTrips()
    {
        var value = new VSMesh
        {
            SubMeshes =
            [
                new VSSubMesh
                {
                    BoundingBox = new BoundingBox(new Vector3(-1), new Vector3(1)),
                    Vertices = [new Vector3(0), new Vector3(1)],
                    PolygonIndices = [new uint[] { 0, 1 }]
                }
            ]
        };

        var result = MessagePackSerializer.Deserialize<VSMesh>(MessagePackSerializer.Serialize(value));

        var subMesh = Assert.Single(result.SubMeshes);
        Assert.Equal(value.SubMeshes[0].BoundingBox.Minimum, subMesh.BoundingBox.Minimum);
        Assert.Equal(value.SubMeshes[0].Vertices, subMesh.Vertices);
        Assert.NotNull(subMesh.PolygonIndices);
        Assert.Equal(value.SubMeshes[0].PolygonIndices![0], subMesh.PolygonIndices![0]);
    }

    [Fact]
    public void VSSector_RoundTrips()
    {
        var value = new VSSector
        {
            Nodes =
            [
                new VSNode
                {
                    Type = "worldNode",
                    DebugName = "base node"
                },
                new VSResourceNode
                {
                    Type = "worldStaticMeshNode",
                    DebugName = "resource node",
                    ResourcePath = (WolvenKit.RED4.Types.ResourcePath)"base\\mesh.mesh"
                },
                new VSCollisionNode
                {
                    Type = "worldCollisionNode",
                    DebugName = "collision node",
                    SectorHash = 42,
                    Actors =
                    [
                        new VSCollisionActor
                        {
                            Transform = new VSTransform
                            {
                                Position = new Vector3(1, 2, 3),
                                Rotation = Quaternion.Identity,
                                Scale = Vector3.One
                            },
                            Shapes =
                            [
                                new VSCollisionBoxShape
                                {
                                    Transform = new VSTransform
                                    {
                                        Position = Vector3.Zero,
                                        Rotation = Quaternion.Identity,
                                        Scale = new Vector3(2, 3, 4)
                                    }
                                },
                                new VSCollisionCapsuleShape
                                {
                                    Transform = new VSTransform
                                    {
                                        Position = new Vector3(1, 0, 0),
                                        Rotation = Quaternion.Identity,
                                        Scale = new Vector3(1, 2, 1)
                                    }
                                },
                                new VSCollisionSphereShape
                                {
                                    Transform = new VSTransform
                                    {
                                        Position = new Vector3(0, 1, 0),
                                        Rotation = Quaternion.Identity,
                                        Scale = new Vector3(3)
                                    }
                                },
                                new VSCollisionMeshShape
                                {
                                    Transform = new VSTransform
                                    {
                                        Position = Vector3.Zero,
                                        Rotation = Quaternion.Identity,
                                        Scale = Vector3.One
                                    },
                                    Hash = 7
                                }
                            ]
                        }
                    ]
                },
                new VSCookedNode
                {
                    Type = "worldCookedNode",
                    DebugName = "cooked node",
                    InnerNodes =
                    [
                        new VSInnerResourceNode
                        {
                            ResourcePath = (WolvenKit.RED4.Types.ResourcePath)"base\\inner.mesh"
                        },
                        new VSInnerCollisionNode
                        {
                            SectorHash = 84,
                            Actors =
                            [
                                new VSCollisionActor
                                {
                                    Transform = new VSTransform
                                    {
                                        Position = new Vector3(7, 8, 9),
                                        Rotation = Quaternion.Identity,
                                        Scale = Vector3.One
                                    },
                                    Shapes = []
                                }
                            ]
                        }
                    ]
                }
            ],
            NodeData =
            [
                new VSNodeData
                {
                    Transforms =
                    [
                        new VSTransform
                        {
                            Position = new Vector3(4, 5, 6),
                            Rotation = Quaternion.Identity,
                            Scale = new Vector3(2, 3, 4)
                        },
                        new VSTransform
                        {
                            Position = new Vector3(7, 8, 9),
                            Rotation = Quaternion.Identity,
                            Scale = Vector3.One
                        }
                    ],
                    NodeIndex = 3,
                    InnerNodeIndex = 1,
                    AABB = new BoundingBox(new Vector3(-1, -2, -3), new Vector3(1, 2, 3))
                }
            ]
        };

        var result = MessagePackSerializer.Deserialize<VSSector>(MessagePackSerializer.Serialize(value));

        Assert.Equal(4, result.Nodes.Length);

        var baseNode = Assert.IsType<VSNode>(result.Nodes[0]);
        Assert.Equal("worldNode", baseNode.Type);
        Assert.Equal("base node", baseNode.DebugName);

        var resourceNode = Assert.IsType<VSResourceNode>(result.Nodes[1]);
        Assert.Equal("worldStaticMeshNode", resourceNode.Type);
        Assert.Equal("resource node", resourceNode.DebugName);
        Assert.Equal("base\\mesh.mesh", resourceNode.ResourcePath.GetResolvedText());

        var collisionNode = Assert.IsType<VSCollisionNode>(result.Nodes[2]);
        Assert.Equal("worldCollisionNode", collisionNode.Type);
        Assert.Equal("collision node", collisionNode.DebugName);
        Assert.Equal(42UL, collisionNode.SectorHash);
        var actor = Assert.Single(collisionNode.Actors);
        Assert.Equal(new Vector3(1, 2, 3), actor.Transform.Position);
        Assert.Equal(4, actor.Shapes.Length);
        var box = Assert.IsType<VSCollisionBoxShape>(actor.Shapes[0]);
        Assert.Equal(new Vector3(2, 3, 4), box.Transform.Scale);
        var capsule = Assert.IsType<VSCollisionCapsuleShape>(actor.Shapes[1]);
        Assert.Equal(new Vector3(1, 2, 1), capsule.Transform.Scale);
        var sphere = Assert.IsType<VSCollisionSphereShape>(actor.Shapes[2]);
        Assert.Equal(new Vector3(3), sphere.Transform.Scale);
        var mesh = Assert.IsType<VSCollisionMeshShape>(actor.Shapes[3]);
        Assert.Equal(7UL, mesh.Hash);

        var cookedNode = Assert.IsType<VSCookedNode>(result.Nodes[3]);
        Assert.Equal("worldCookedNode", cookedNode.Type);
        Assert.Equal("cooked node", cookedNode.DebugName);
        Assert.Equal(2, cookedNode.InnerNodes.Length);
        var innerResourceNode = Assert.IsType<VSInnerResourceNode>(cookedNode.InnerNodes[0]);
        Assert.Equal("base\\inner.mesh", innerResourceNode.ResourcePath.GetResolvedText());
        var innerCollisionNode = Assert.IsType<VSInnerCollisionNode>(cookedNode.InnerNodes[1]);
        Assert.Equal(84UL, innerCollisionNode.SectorHash);
        Assert.Equal(new Vector3(7, 8, 9), Assert.Single(innerCollisionNode.Actors).Transform.Position);

        var nodeData = Assert.Single(result.NodeData);
        Assert.Equal(3, nodeData.NodeIndex);
        Assert.Equal(1, nodeData.InnerNodeIndex);
        Assert.Equal(2, nodeData.Transforms.Length);
        Assert.Equal(new Vector3(4, 5, 6), nodeData.Transforms[0].Position);
        Assert.Equal(new Vector3(2, 3, 4), nodeData.Transforms[0].Scale);
        Assert.Equal(new Vector3(7, 8, 9), nodeData.Transforms[1].Position);
        Assert.NotNull(nodeData.AABB);
        Assert.Equal(new Vector3(-1, -2, -3), nodeData.AABB!.Value.Minimum);
        Assert.Equal(new Vector3(1, 2, 3), nodeData.AABB.Value.Maximum);
    }
}
