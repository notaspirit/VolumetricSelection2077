using VolumetricSelection2077.Core.Enums;

namespace VolumetricSelection2077.Core.Extensions;

public static class EnumExtensions
{
    public static bool ModdedEnabled(this WorldDataSource wds) => wds switch
    {
        WorldDataSource.VanillaOnly => false,
        WorldDataSource.ModdedOnly => true,
        WorldDataSource.All => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wds), wds, null)
    };
    public static bool VanillaEnabled(this WorldDataSource wds) => wds switch
    {
        WorldDataSource.VanillaOnly => true,
        WorldDataSource.ModdedOnly => false,
        WorldDataSource.All => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wds), wds, null)
    };
}