using System.Text.RegularExpressions;
using VolumetricSelection2077.Core.Models;

namespace VolumetricSelection2077.Core.Components;

public class ResourcePathFilter : IVSNodeQueryFilter
{
    public List<string> ResourcePathRegexPatterns = [];
    public bool Required { get; set; } = false;

    public bool Filter(VSNodeData nodeData, IVSNode node, int index)
    {
        if (ResourcePathRegexPatterns.Count == 0)
            return true;
        
        var resNode = node switch
        {
            IVSResourceNode resourceNode => resourceNode,
            VSCookedNode cookedNode when nodeData.InnerNodeIndex < cookedNode.InnerNodes.Length &&
                                         cookedNode.InnerNodes[nodeData.InnerNodeIndex] is IVSResourceNode
                                             innerResourceNode => innerResourceNode,
            _ => null
        };

        if (resNode is null)
            return false;

        var resourcePath = resNode.ResourcePath.GetResolvedText() ?? string.Empty;
        return ResourcePathRegexPatterns.Any(rg => Regex.IsMatch(resourcePath, rg));
    }
}