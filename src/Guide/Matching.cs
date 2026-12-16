using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace Handy.Guide;

public static class Matching
{
    public static bool CodeMatches(AssetLocation[] patterns, AssetLocation? code)
    {
        if (code == null) return false;
        foreach (var pattern in patterns)
        {
            if (WildcardUtil.Match(pattern, code)) return true;
        }
        return false;
    }

    // every attribute must match, a missing bool counts as false since the game reads it that way too
    // (a crock without "sealed" isn't sealed)
    public static bool AttributesMatch(JObject expected, ITreeAttribute tree)
    {
        foreach (var (key, token) in expected)
        {
            if (token == null) continue;
            object? actual = tree[key]?.GetValue();
            switch (token.Type)
            {
                case JTokenType.Boolean:
                    if ((actual as bool? ?? false) != token.Value<bool>()) return false;
                    break;
                case JTokenType.Integer:
                case JTokenType.Float:
                    if (actual == null) return false;
                    try
                    {
                        if (Convert.ToDouble(actual) != token.Value<double>()) return false;
                    }
                    catch (Exception)
                    {
                        return false;
                    }
                    break;
                default:
                    if (actual?.ToString() != token.ToString()) return false;
                    break;
            }
        }
        return true;
    }
}
