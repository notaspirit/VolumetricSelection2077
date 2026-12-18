using MessagePack;
using SharpDX;
using WEnums = WolvenKit.RED4.Types.Enums;
using ResourcePath = WolvenKit.RED4.Types.ResourcePath;

namespace VolumetricSelection2077.Core.Models
{
    [MessagePackObject]
    public class VSSector
    {
        [Key(0)]
        public required IVSNode[] Nodes { get; set; }
    
        [Key(1)]
        public required VSNodeData[] NodeData { get; set; }
    }

    [MessagePackObject]
    public class VSTransform
    {
        [Key(0)] 
        public Vector3 Position { get; set; } = new(0);

        [Key(1)] 
        public Quaternion Rotation { get; set; } = Quaternion.Identity;

        [Key(2)] public Vector3 Scale { get; set; } = new(1);
    }

    [MessagePackObject]
    public class VSNodeData
    {
        [Key(0)]
        public required VSTransform[] Transforms { get; set; }
    
        [Key(1)]
        public int NodeIndex { get; set; }
        
        [Key(2)]
        public int InnerNodeIndex { get; set; }
        
        [Key(3)]
        public BoundingBox? AABB { get; set; }
    }
    
    [Union(0, typeof(VSInnerCollisionNode))]
    [Union(1, typeof(VSInnerResourceNode))]
    public interface IVSInnterNode { }
    public interface IVSCollisionNode
    {
        ulong SectorHash { get; set; }
        VSCollisionShape[][] Shapes { get; set; }
    }

    public interface IVSResourceNode
    {
        ResourcePath ResourcePath { get; set; }
    }
    
    [Union(0, typeof(VSNode))]
    [Union(1, typeof(VSCollisionNode))]
    [Union(2, typeof(VSResourceNode))]
    [Union(3, typeof(VSCookedNode))]
    public interface IVSNode
    {
        string Type { get; set; }
        string DebugName { get; set; }
    }
    
    [Union(0, typeof(VSCollisionNode))]
    [Union(1, typeof(VSResourceNode))]
    [Union(2, typeof(VSCookedNode))]
    [MessagePackObject]
    public class VSNode : IVSNode
    {
        [Key(0)] 
        public string Type { get; set; } = "worldNode";
    
        [Key(1)]
        public string DebugName { get; set; } = "";
    }

    [MessagePackObject]
    public class VSCookedNode : VSNode
    {
        [Key(10)]
        public IVSInnterNode[] InnerNodes { get; set; }
    }
    
    [MessagePackObject]
    public class VSCollisionNode : VSNode, IVSCollisionNode
    {
        [Key(10)]
        public ulong SectorHash { get; set; }

        [Key(11)] 
        public VSCollisionShape[][] Shapes { get; set; } = [];
    }

    [MessagePackObject]
    public class VSResourceNode : VSNode, IVSResourceNode
    {
        [Key(100)] 
        public ResourcePath ResourcePath { get; set; }
    }

    [MessagePackObject]
    public class VSInnerResourceNode : IVSInnterNode, IVSResourceNode
    {
        [Key(0)]
        public ResourcePath ResourcePath { get; set; }
    }
    
    [MessagePackObject]
    public class VSInnerCollisionNode : IVSInnterNode, IVSCollisionNode
    {
        [Key(10)]
        public ulong SectorHash { get; set; }

        [Key(11)] 
        public VSCollisionShape[][] Shapes { get; set; } = [];
    }

    [Union(0, typeof(VSCollisionBoxShape))]
    [Union(1, typeof(VSCollisionCapsuleShape))]
    [Union(2, typeof(VSCollisionSphereShape))]
    [Union(3, typeof(VSCollisionMeshShape))]
    [MessagePackObject]
    public abstract class VSCollisionShape
    {
        /// <summary>
        /// World transform with the collision actor transform already folded in.
        /// </summary>
        [Key(0)] 
        public VSTransform Transform { get; set; } = new();

        /// <summary>
        /// Shape dimensions in local space. Used as half extents for primitive shapes.
        /// </summary>
        [Key(1)]
        public Vector3 Size { get; set; } = new(1);
    }

    [MessagePackObject]
    public class VSCollisionMeshShape : VSCollisionShape
    {
        [Key(10)]
        public ulong Hash { get; set; }
    }
    
    [MessagePackObject]
    public class VSCollisionBoxShape : VSCollisionShape
    {

    }

    [MessagePackObject]
    public class VSCollisionCapsuleShape : VSCollisionShape
    {

    }
    
    [MessagePackObject]
    public class VSCollisionSphereShape : VSCollisionShape
    {

    }
    
}