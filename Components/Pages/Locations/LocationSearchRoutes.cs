using Clayzor.Lib.Web.Controls.Services;
using System.Globalization;
using Clayzor.Lib.Entities;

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
    /// <summary>Проверяет идентификатор вызова и адрес возврата по настройкам ClaySelect.</summary>
    public static bool IsAllowedReturn(string? requestId, string? returnOrigin, string baseUrl, IConfiguration config) =>
        Guid.TryParseExact(requestId, "N", out _) && Uri.TryCreate(baseUrl, UriKind.Absolute, out var origin) &&
        ClayReturnOrigins.Allows(origin, returnOrigin, ClayReturnOrigins.For(config, "Locations"));

    /// <summary>Проверяет legacy-ограничения возврата расположения по типу рабочего места.</summary>
    public static bool CanReturnLocation(int id, int workPlace, string? condition)
    {
        if (id == (int)Расположения.На_руках || id == (int)Расположения.На_починку)
            return false;
        if (string.IsNullOrWhiteSpace(condition) || condition == "-1") return true;
        return condition.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(token => int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var allowed) && allowed == workPlace);
    }

    /// <summary>Разбирает id/idloc и socket=1; явный id=0 открывает дерево без выбранного расположения.</summary>
    public static bool TryTarget(string? id, string? idloc, string? socket, out LocationSearchTarget target)
    {
        target = new(null, null);
        var hasId = !string.IsNullOrWhiteSpace(id);
        var value = hasId ? id : idloc;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            return false;
        if (parsed == 0)
        {
            if (socket == "1" && hasId) return false;
            target = new(0, null);
            return true;
        }
        target = socket == "1" && hasId ? new(null, parsed) : new(parsed, null);
        return true;
    }
}
