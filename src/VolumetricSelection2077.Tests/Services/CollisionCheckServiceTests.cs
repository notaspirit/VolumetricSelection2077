using SharpDX;
using VolumetricSelection2077.Core.Models;
using VolumetricSelection2077.Core.Services;

namespace VolumetricSelection2077.Tests.Services;

public class CollisionCheckServiceTests
{
    private static readonly BoundingBox SelectionAabb =
        new(new Vector3(-5), new Vector3(5));

    private static readonly OrientedBoundingBox SelectionObb =
        new(new Vector3(-5), new Vector3(5));

    private static VSTransform Transform(Vector3? position = null, Vector3? scale = null)
    {
        return new VSTransform
        {
            Position = position ?? Vector3.Zero,
            Rotation = Quaternion.Identity,
            Scale = scale ?? Vector3.One
        };
    }

    private static VSMesh UnitMesh() => new()
    {
        SubMeshes =
        [
            new VSSubMesh
            {
                BoundingBox = new BoundingBox(new Vector3(-1), new Vector3(1)),
                Vertices = null,
                PolygonIndices = null
            }
        ]
    };

    [Fact]
    public void IsCollisionBoxInsideSelectionBox_TrueWhenOverlapping()
    {
        var shape = new VSCollisionBoxShape
        {
            Transform = Transform(),
            Size = Vector3.One
        };

        Assert.True(CollisionCheckService.IsCollisionBoxInsideSelectionBox(
            shape, SelectionAabb, SelectionObb));
    }

    [Fact]
    public void IsCollisionBoxInsideSelectionBox_FalseWhenDisjoint()
    {
        var shape = new VSCollisionBoxShape
        {
            Transform = Transform(new Vector3(100)),
            Size = Vector3.One
        };

        Assert.False(CollisionCheckService.IsCollisionBoxInsideSelectionBox(
            shape, SelectionAabb, SelectionObb));
    }

    [Fact]
    public void IsCollisionCapsuleInsideSelectionBox_TrueWhenOverlapping()
    {
        var shape = new VSCollisionCapsuleShape
        {
            Transform = Transform(),
            Size = new Vector3(1, 2, 1)
        };

        Assert.True(CollisionCheckService.IsCollisionCapsuleInsideSelectionBox(
            shape, SelectionAabb, SelectionObb));
    }

    [Fact]
    public void IsCollisionCapsuleInsideSelectionBox_FalseWhenDisjoint()
    {
        var shape = new VSCollisionCapsuleShape
        {
            Transform = Transform(new Vector3(100)),
            Size = new Vector3(1, 2, 1)
        };

        Assert.False(CollisionCheckService.IsCollisionCapsuleInsideSelectionBox(
            shape, SelectionAabb, SelectionObb));
    }

    [Fact]
    public void IsCollisionSphereInsideSelectionBox_TrueWhenOverlapping()
    {
        var shape = new VSCollisionSphereShape
        {
            Transform = Transform(),
            Size = new Vector3(1)
        };

        Assert.True(CollisionCheckService.IsCollisionSphereInsideSelectionBox(
            shape, SelectionObb));
    }

    [Fact]
    public void IsCollisionSphereInsideSelectionBox_FalseWhenDisjoint()
    {
        var shape = new VSCollisionSphereShape
        {
            Transform = Transform(new Vector3(100)),
            Size = new Vector3(1)
        };

        Assert.False(CollisionCheckService.IsCollisionSphereInsideSelectionBox(
            shape, SelectionObb));
    }

    [Fact]
    public void IsMeshInsideBox_WithMatrix_TrueWhenOverlapping()
    {
        Assert.True(CollisionCheckService.IsMeshInsideBox(UnitMesh(), SelectionObb, SelectionAabb, Matrix.Identity));
    }

    [Fact]
    public void IsMeshInsideBox_WithMatrix_FalseWhenDisjoint()
    {
        Assert.False(CollisionCheckService.IsMeshInsideBox(UnitMesh(), SelectionObb, SelectionAabb,
            Matrix.Translation(new Vector3(100))));
    }

    [Fact]
    public void IsMeshInsideBox_WithTransforms_ReturnsIndicesOfMatchingTransforms()
    {
        VSTransform[] transforms =
        [
            Transform(new Vector3(100)),
            Transform(),
            Transform()
        ];

        var result = CollisionCheckService.IsMeshInsideBox(UnitMesh(), SelectionObb, SelectionAabb, transforms);

        Assert.Equal(new[] { 1, 2 }, result);
    }

    [Fact]
    public void IsMeshInsideBox_WithTransforms_ReturnsEmptyWhenNoTransformMatches()
    {
        VSTransform[] transforms =
        [
            Transform(new Vector3(100)),
            Transform(new Vector3(-100))
        ];

        var result = CollisionCheckService.IsMeshInsideBox(UnitMesh(), SelectionObb, SelectionAabb, transforms);

        Assert.Empty(result);
    }

    [Fact]
    public void IsCollisionMeshInsideSelectionBox_AppliesFoldedShapeTransform()
    {
        Assert.True(CollisionCheckService.IsCollisionMeshInsideSelectionBox(
            UnitMesh(), SelectionObb, SelectionAabb, Transform()));

        Assert.False(CollisionCheckService.IsCollisionMeshInsideSelectionBox(
            UnitMesh(), SelectionObb, SelectionAabb, Transform(new Vector3(100))));
    }
}
