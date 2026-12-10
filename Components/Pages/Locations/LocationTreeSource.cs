using System.Globalization;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Tree.DataSources;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Dapper;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

internal sealed class LocationTreeSource(DbManager db, ILogger<LocationTreeSource> logger, Action<int?> setFilterTotal) : IClayTreeDataSource
{
    private bool _filterFollowup;

    public async Task<ClayTreeLoadResult> LoadLevelAsync(ClayTreeLoadRequest request, CancellationToken ct = default)
    {
        try
        {
            if (request.Parent is null && _filterFollowup)
            {
                _filterFollowup = false;
                return new([]);
            }
            var parentId = request.Parent?.RawId is int id ? id : (int?)null;
            var rows = await LocationSearchData.ReadTreeLevelAsync(db, parentId, ct);
            if (request.Parent is null) setFilterTotal(null);
            return new(rows.Select(row => Map(row, request.Parent)).ToArray());
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Не удалось загрузить уровень дерева расположений");
            return new([], "Не удалось загрузить расположения. Повторите загрузку.");
        }
    }

    public async Task<ClayTreeLoadResult> LoadFilteredAsync(string whereClause, DynamicParameters dp, int max, CancellationToken ct = default)
    {
        try
        {
            var result = await LocationSearchData.ReadTreeFilterAsync(db, whereClause, dp, Math.Min(max, 100), ct);
            ct.ThrowIfCancellationRequested();
            _filterFollowup = true;
            setFilterTotal(result.Total);
            return new(result.Rows.Select(row => Map(row, null, filtered: true)).ToArray());
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Не удалось отфильтровать дерево расположений");
            return new([], "Не удалось отфильтровать расположения. Повторите поиск.");
        }
    }

    private static ClayTreeNode Map(LocationTreeRow row, ClayTreeNode? parent, bool filtered = false) => new()
    {
        Id = row.Id.ToString(CultureInfo.InvariantCulture), RawId = row.Id, ParentId = row.ParentId,
        Text = row.Text, Left = row.Left, Right = row.Right, HasChildren = row.HasChildren,
        Level = parent is null ? 0 : parent.Level + 1, Parent = parent,
        IsMatch = row.IsMatch, HasMatchChildren = row.HasMatchChildren,
        IsLoaded = filtered && row.HasMatchChildren, IsExpanded = filtered && row.HasMatchChildren,
        Raw = new Dictionary<string, object?>
        {
            [nameof(row.LocationPath)] = row.LocationPath,
            [nameof(row.WorkPlace)] = row.WorkPlace,
            [nameof(row.Office)] = row.Office,
            [nameof(row.Closed)] = row.Closed,
            [nameof(row.EmployeeCount)] = row.EmployeeCount,
            [nameof(row.OrganizedWorkplace)] = row.OrganizedWorkplace,
        },
    };
}
