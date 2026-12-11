using System.Text.RegularExpressions;
using Clayzor.Lib.Entities.Locations;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Фрагмент текста подключения и необязательная ссылка на оборудование.</summary>
public sealed record LocationNetworkConnection(string Text, int? EquipmentId);

/// <summary>Разбирает список сетевых имён без потери исходных разделителей.</summary>
public static class LocationNetworkConnections
{
    private static readonly Regex Separator = new(@"([,;\s]+)", RegexOptions.Compiled);

    /// <summary>Возвращает ключ соответствия строки сети и сетевого имени.</summary>
    public static string Key(int networkId, string networkName) =>
        $"{networkId}\n{networkName.ToUpperInvariant()}";

    /// <summary>Сопоставляет токены строки с пакетно загруженными идентификаторами.</summary>
    public static IReadOnlyList<LocationNetworkConnection> Parse(
        LocationNetworkRow row, IReadOnlyDictionary<string, int> equipment)
    {
        if (string.IsNullOrEmpty(row.Connected)) return [];
        return Separator.Split(row.Connected).Where(part => part.Length > 0).Select(part =>
            Separator.IsMatch(part) && part.All(char.IsWhiteSpace)
                ? new LocationNetworkConnection(part, null)
                : equipment.TryGetValue(Key(row.Id, part), out var id)
                    ? new LocationNetworkConnection(part, id)
                    : new LocationNetworkConnection(part, null)).ToArray();
    }
}
