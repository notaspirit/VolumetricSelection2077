namespace VolumetricSelection2077.Core.Extensions;

public static class CollectionExtensions
{
    public static bool IsInRange<T>(this ICollection<T> collection, int index)
    {
        return (uint)index < (uint)collection.Count;
    }

    public static bool TryGetElementAt<T>(this ICollection<T> collection, int index, out T? element)
    {
        if (!collection.IsInRange(index))
        {
            element = default;
            return false;
        }

        element = collection.ElementAt(index);
        return true;
    }
}