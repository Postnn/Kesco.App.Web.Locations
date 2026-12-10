using System.Globalization;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Начальный выбор Search из legacy query-параметров.</summary>
public sealed record LocationSearchTarget(int? LocationId, int? SocketId)
{
    /// <summary>Требуется ли разрешить код розетки перед загрузкой расположения.</summary>
    public bool ResolveSocket => SocketId is > 0;
}

/// <summary>Чистый разбор маршрута Search.</summary>
public static class LocationSearchRoutes
{
    /// <summary>Разбирает id/idloc и socket=1 без принятия отрицательных или нулевых кодов.</summary>
    public static bool TryTarget(string? id, string? idloc, string? socket, out LocationSearchTarget target)
    {
        target = new(null, null);
        var hasId = !string.IsNullOrWhiteSpace(id);
        var value = hasId ? id : idloc;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            return false;
        target = socket == "1" && hasId ? new(null, parsed) : new(parsed, null);
        return true;
    }
}
