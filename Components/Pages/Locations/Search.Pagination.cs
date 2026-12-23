using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

public partial class Search
{
    private sealed record Selection(long Generation, int Size, string Order, string? Filter, string? Search);
    private sealed record ReadFailure(string Text, ClayGridOptions Options, string EmptyText, Func<Task> Retry);

    private readonly Dictionary<ClayDataQuery, Selection> _accepted = new();
    private readonly Dictionary<ClayDataQuery, ReadFailure> _failures = new();
    private int? _requestedId;
    private bool _changingLocation;
    private long _readingGeneration = -1;
    private long _restoring = -1;
    private long _restored = -1;
    private ClayGrid<LocationSocketRow>? _socketGrid;
    private ClayGrid<LocationEmployeeRow>? _employeeGrid;
    private ClayGrid<LocationPersonRow>? _personGrid;
    private ClayGrid<LocationNetworkRow>? _networkGrid;

    private bool PanelCurrent(long generation) =>
        !_changingLocation && IsCurrent(generation) && generation == _detailsGeneration &&
        _selected is { } location && _requestedId == location.Id;

    private bool Available(ClayDataQuery state) =>
        PanelCurrent(_detailsGeneration) && !_reads.ContainsKey(state) && !_failures.ContainsKey(state);

    private bool SocketCurrent(LocationSocketRow row) =>
        Available(_socketQuery) && _sockets.Rows.Contains(row);

    private bool CurrentRow(long generation, object row) => PanelCurrent(generation) && row switch
    {
        LocationSocketRow item => SocketCurrent(item),
        LocationNetworkRow item => Available(_networkQuery) && _network.Rows.Contains(item),
        LocationEmployeeRow item => Available(_employeeQuery) && _employees.Rows.Contains(item),
        LocationEquipmentRow item => Available(_equipmentQuery) && _equipment.Rows.Contains(item),
        LocationPersonRow item => Available(_personQuery) && _persons.Rows.Contains(item),
        _ => false
    };

    private string? RowUrl(ClayDataQuery state, string key, int? id) =>
        Available(state) ? CardUrl(key, id) : null;

    private string SectionTitle(ClayDataQuery state) => state == _socketQuery ? "Розетки"
        : state == _networkQuery ? "Сеть" : state == _employeeQuery ? "Сотрудники"
        : state == _equipmentQuery ? "Оборудование" : "Лица";

    private void StartLocation(int id)
    {
        _requestedId = id;
        _changingLocation = true;
        _generation++;
        foreach (var request in _reads.Values.ToArray()) request.Cancel();
        _reads.Clear();
        foreach (var failure in _failures.Values) failure.Options.EmptyText = failure.EmptyText;
        _failures.Clear();
        _accepted.Clear();
        _socketGrid = null;
        _employeeGrid = null;
        _networkGrid = null;
        _personGrid = null;
        _equipmentGrid = null;
    }

    private async Task ChangeLocationAsync(int id)
    {
        if (!_changingLocation || _requestedId != id) StartLocation(id);
        var generation = _generation;
        if (_readingGeneration == generation) return;
        _readingGeneration = generation;
        try
        {
            await LoadLocationAsync(id, generation);
            if (IsCurrent(generation) && _selected?.Id == id)
            {
                _viewState = new(_viewState?.Anchor, id);
                _currentNode = _tree?.FindById(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        catch (Exception ex) when (!_disposed && !_lifetime.IsCancellationRequested)
        {
            if (!IsCurrent(generation)) return;
            Logger.LogError(ex, "Не удалось загрузить сведения выбранного расположения {LocationId}", id);
            ResetDetails();
            _message = "Не удалось загрузить сведения о расположении. Повторите выбор узла.";
        }
        finally
        {
            if (IsCurrent(generation))
            {
                _readingGeneration = -1;
                _changingLocation = false;
            }
        }
    }

    // Восстановление штатного отображения не должно повторно читать уже загруженные страницы.
    private async Task RestoreGridsAsync(long generation)
    {
        if (!PanelCurrent(generation) || _restored == generation) return;
        _restored = _restoring = generation;
        try
        {
            await Restore(_socketGrid, _socketQuery);
            await Restore(_networkGrid, _networkQuery);
            await Restore(_employeeGrid, _employeeQuery);
            await Restore(_equipmentGrid, _equipmentQuery);
            await Restore(_personGrid, _personQuery);
        }
        finally
        {
            if (_restoring == generation) _restoring = -1;
        }

        async Task Restore(IClayGrid? grid, ClayDataQuery state)
        {
            if (grid is null || !PanelCurrent(generation)) return;
            if (state.CompositeFilter is { Nodes.Count: > 0 } filter)
                grid.RestoreFilter((ClayFilterGroupNode)filter.Clone());
            foreach (var sort in state.SortColumns.AsEnumerable().Reverse())
            {
                if (!PanelCurrent(generation)) return;
                await grid.ToggleSort(sort.Column);
                if (sort.Desc && PanelCurrent(generation)) await grid.ToggleSort(sort.Column);
            }
        }
    }

    private Task GridChanged(long generation, ClayDataQuery query, Func<ClayDataQuery, Task> load)
    {
        if (!PanelCurrent(generation) || generation == _restoring) return Task.CompletedTask;
        // ClayGrid меняет своё дерево фильтров на месте. Чтение и повтор используют независимый снимок.
        var snapshot = NewQuery(query);
        snapshot.PageNumber = query.PageNumber;
        return load(snapshot);
    }
}
