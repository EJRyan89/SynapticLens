using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer;

/// <summary>
/// Groups messages into per-device streams keyed by MSH-3 (Sending Application) + MSH-4 (Sending Facility).
/// </summary>
public class DeviceTracker
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public IReadOnlyList<(string DeviceKey, List<ParsedMessage> Messages)> Group(
        IReadOnlyList<ParsedMessage> messages, bool includeLocation = false)
    {
        Dictionary<string, List<ParsedMessage>> groups = new(StringComparer.Ordinal);
        List<string> order = [];

        foreach (ParsedMessage m in messages)
        {
            string key = DeviceKey(m, includeLocation);
            if (!groups.TryGetValue(key, out List<ParsedMessage>? list))
            {
                groups[key] = list = [];
                order.Add(key);
            }
            list.Add(m);
        }

        return order.Select(k =>
        {
            List<ParsedMessage> ordered = [.. groups[k].OrderBy(m => m.StartTime)];
            return (k, ordered);
        }).ToList();
    }

    public static string DeviceKey(ParsedMessage m, bool includeLocation)
    {
        string app = m.Field(Hl7Segments.Msh, 3);
        string fac = m.Field(Hl7Segments.Msh, 4);
        string key = $"{app}|{fac}";
        if (includeLocation)
        {
            key += $"|{m.Field(Hl7Segments.Pv1, 3)}";
        }
        return key;
    }

    #endregion
}
