using SharpDX;

namespace VolumetricSelection2077.Core.Models;

public class Vector3MinMax
{
    public Vector3 Min { get; set; } = new (float.MaxValue);
    public Vector3 Max { get; set; } = new (float.MinValue);

    public void AddPoints(params IEnumerable<Vector3> points)
    {
        foreach (var point in points)
        {
            Min = Vector3.Min(Min, point);
            Max = Vector3.Max(Max, point);
        }
    }
    
    public void AddPoints(params IEnumerable<VSTransform> points)
    {
        foreach (var transform in points)
        {
            Min = Vector3.Min(Min, transform.Position);
            Max = Vector3.Max(Max, transform.Position);
        }
    }

    public BoundingBox GetBoundingBox(float? fallbackExtends = null)
    {
        if (fallbackExtends is { } fe && Min == Max)
        {
            return new BoundingBox(Min - new Vector3(fe), Max + new Vector3(fe));
        }
        return new BoundingBox(Min, Max);
    }
}