using System.Globalization;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Menu.Queries;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Рабочее место «Расположения и розетки»: дерево и read-only связанные секции.</summary>
public partial class Search : IAsyncDisposable, IClayTreeStateStore
{
    private static readonly LocationGridPage<LocationSocketRow> EmptySockets = new([], 0);
    private static readonly LocationGridPage<LocationNetworkRow> EmptyNetwork = new([], 0);
    private static readonly LocationGridPage<LocationEmployeeRow> EmptyEmployees = new([], 0);
    private static readonly LocationGridPage<LocationEquipmentRow> EmptyEquipment = new([], 0);
    private static readonly LocationGridPage<LocationPersonRow> EmptyPersons = new([], 0);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly ClayDataQuery _socketQuery = new() { PageSize = 100 };
    private readonly ClayDataQuery _networkQuery = new() { PageSize = 60 };
    private readonly ClayDataQuery _employeeQuery = new() { PageSize = 100 };
    private readonly ClayDataQuery _equipmentQuery = new() { PageSize = 50 };
    private readonly ClayDataQuery _personQuery = new() { PageSize = 100 };
    private readonly ClayGridOptions _socketOptions = DetailOptions("location-sockets", 100, "На данном расположении нет розеток");
    private readonly ClayGridOptions _networkOptions = DetailOptions("location-network", 60, "Нет данных", pagination: true);
    private readonly ClayGridOptions _employeeOptions = DetailOptions("location-employees", 100, "Сотрудники не найдены");
    private readonly ClayGridOptions _equipmentOptions = DetailOptions("location-equipment", 50, "На данном расположении нет оборудования", pagination: true);
    private readonly ClayGridOptions _personOptions = DetailOptions("location-persons", 100, " ");

    private ClayTreeView? _tree;
    private ClayTreeOptions? _treeOptions;
    private LocationTreeSource? _source;
    private LocationDetails? _selected;
    private LocationNearestPrinter? _printer;
    private LocationViewState? _viewState;
    private Employee? CurrentUser { get; set; }
    private LocationGridPage<LocationSocketRow> _sockets = EmptySockets;
    private LocationGridPage<LocationNetworkRow> _network = EmptyNetwork;
    private LocationGridPage<LocationEmployeeRow> _employees = EmptyEmployees;
    private LocationGridPage<LocationEquipmentRow> _equipment = EmptyEquipment;
    private LocationGridPage<LocationPersonRow> _persons = EmptyPersons;
    private int? _total;
    private int _clid;
    private long _generation;
    private bool _loading = true;
    private bool _disposed;
    private string? _message;

    /// <summary>Начальный код расположения или розетки.</summary>
    [SupplyParameterFromQuery(Name = "id")] public string? Id { get; set; }
    /// <summary>Старый псевдоним кода расположения.</summary>
    [SupplyParameterFromQuery(Name = "idloc")] public string? IdLocation { get; set; }
    /// <summary>Признак выбора по коду розетки.</summary>
    [SupplyParameterFromQuery(Name = "socket")] public string? Socket { get; set; }
    /// <summary>Код клиентской настройки.</summary>
    [SupplyParameterFromQuery(Name = "CLID")] public string? ClientId { get; set; }

    [Inject] private DbManager Db { get; set; } = null!;
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private IConfiguration Configuration { get; set; } = null!;
    [Inject] private ClayFormWindowService Windows { get; set; } = null!;
    [Inject] private ILogger<LocationTreeSource> TreeLogger { get; set; } = null!;
    [Inject] private ILogger<Search> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        var generation = ++_generation;
        try
        {
            if (!LocationSearchRoutes.TryTarget(Id, IdLocation, Socket, out var target))
            {
                _message = "Некорректный код расположения или розетки.";
                return;
            }
            if (!string.IsNullOrWhiteSpace(ClientId) &&
                (!int.TryParse(ClientId, NumberStyles.None, CultureInfo.InvariantCulture, out _clid) || _clid < 0))
            {
                _message = "Некорректный код клиентской настройки.";
                return;
            }
            var identity = (await Authentication.GetAuthenticationStateAsync()).User.Identity;
            CurrentUser = await Employee.GetCurrentWithRolesAsync(Db,
                identity?.IsAuthenticated == true ? identity.Name : null, _lifetime.Token);
            if (CurrentUser is null)
            {
                _message = "Не удалось подтвердить текущего сотрудника.";
                return;
            }
            _viewState = await LocationSearchData.LoadViewStateAsync(Db, _clid, _lifetime.Token);
            var initialId = target.ResolveSocket
                ? await LocationSearchData.ResolveSocketLocationAsync(Db, target.SocketId!.Value, _lifetime.Token)
                : target.LocationId;
            if (target.ResolveSocket && initialId is not > 0)
            {
                _message = "Розетка не найдена или не связана с расположением.";
                return;
            }
            initialId ??= _viewState?.Selected;
            _source = new(Db, TreeLogger, total => _ = InvokeAsync(() =>
            {
                if (_disposed) return;
                _total = total;
                StateHasChanged();
            }));
            _treeOptions = BuildTreeOptions();
            if (initialId is > 0)
            {
                _viewState = new(initialId, initialId);
                await LoadLocationAsync(initialId.Value, generation);
            }
        }
        catch (Exception ex) when (!_disposed && !_lifetime.IsCancellationRequested)
        {
            Logger.LogError(ex, "Не удалось выполнить первичную загрузку Search Locations");
            _message = "Не удалось загрузить расположения. Откройте страницу повторно.";
        }
        finally
        {
            if (!_disposed && generation == _generation)
            {
                _loading = false;
                await InvokeAsync(StateHasChanged);
            }
        }
    }

    private ClayTreeOptions BuildTreeOptions() => new()
    {
        TreeId = "locations-search",
        HierarchyMode = ClayTreeHierarchyMode.ParentKey,
        Schema = new()
        {
            IdColumn = "Id", TextColumn = "Text", ParentColumn = "ParentId",
            LeftColumn = "Left", RightColumn = "Right", RootParentValue = 0,
            ExtraColumns = ["LocationPath", "WorkPlace", "Office", "Closed", "EmployeeCount", "OrganizedWorkplace"],
        },
        SelectSql = "Locations custom source",
        LoadStatePathAsync = key => int.TryParse(key, out var id) && id > 0
            ? LocationSearchData.ReadPathAsync(Db, id, _lifetime.Token)
            : Task.FromResult<IReadOnlyList<string>>([]),
        PersistExpandedState = true,
        ShowLines = true,
        ShowFilterToolbar = false,
        MaxFilterRecords = 100,
        FilterDefaults = new Dictionary<string, object?> { ["Closed"] = false },
        FilterColumns =
        [
            new() { SqlName = "Id", DisplayName = "Код расположения", ColumnType = ColumnType.Number, UrlKey = "code" },
            new() { SqlName = "Text", DisplayName = "Расположение", ColumnType = ColumnType.Text, UrlKey = "search" },
            new() { SqlName = "LocationPath", DisplayName = "Путь расположения", ColumnType = ColumnType.Text },
            new() { SqlName = "WorkPlace", DisplayName = "Рабочее место", ColumnType = ColumnType.Number },
            new() { SqlName = "Office", DisplayName = "Офис", ColumnType = ColumnType.Number },
            new() { SqlName = "ChangedByName", DisplayName = "Изменил", ColumnType = ColumnType.Text },
            new() { SqlName = "ChangedAt", DisplayName = "Изменено", ColumnType = ColumnType.Date },
            new() { SqlName = "Closed", DisplayName = "Закрыто", ColumnType = ColumnType.Boolean },
        ],
    };

    private async Task SelectNodeAsync(ClayTreeNode node)
    {
        if (node.RawId is not int id || id <= 0) return;
        var generation = ++_generation;
        try
        {
            await LoadLocationAsync(id, generation);
            _viewState = new(_viewState?.Anchor, id);
        }
        catch (Exception ex) when (!_disposed && !_lifetime.IsCancellationRequested)
        {
            Logger.LogError(ex, "Не удалось загрузить сведения выбранного расположения {LocationId}", id);
            if (generation == _generation) _message = "Не удалось загрузить сведения о расположении. Повторите попытку.";
        }
    }

    private async Task LoadLocationAsync(int id, long generation)
    {
        var location = await LocationSearchData.ReadLocationAsync(Db, id, _lifetime.Token);
        if (!IsCurrent(generation)) return;
        if (location is null)
        {
            ResetDetails();
            _message = "Расположение не найдено.";
            return;
        }
        _selected = location;
        _message = null;
        try
        {
            _printer = await LocationSearchData.ReadNearestPrinterAsync(Db, location.Left, location.Right, _lifetime.Token);
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _printer = null;
        }
        await LoadSocketsAsync(NewQuery(_socketQuery));
        await LoadNetworkAsync(NewQuery(_networkQuery));
        await LoadEmployeesAsync(NewQuery(_employeeQuery));
        await LoadEquipmentAsync(NewQuery(_equipmentQuery));
        await LoadPersonsAsync(NewQuery(_personQuery));
    }

    private Task LoadSocketsAsync(ClayDataQuery query) => LoadAsync(_socketQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadSocketsAsync(Db, id, order, page, size, ct), value => _sockets = value);

    private Task LoadNetworkAsync(ClayDataQuery query) => LoadAsync(_networkQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadNetworkAsync(Db, id, order, page, size, ct), value => _network = value);

    private Task LoadEmployeesAsync(ClayDataQuery query) => LoadAsync(_employeeQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadEmployeesAsync(Db, id, order, page, size, ct), value => _employees = value);

    private Task LoadEquipmentAsync(ClayDataQuery query) => LoadAsync(_equipmentQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadEquipmentAsync(Db, id, order, page, size, ct), value => _equipment = value);

    private Task LoadPersonsAsync(ClayDataQuery query) => LoadAsync(_personQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadPersonsAsync(Db, id, order, page, size, ct), value => _persons = value);

    private async Task LoadAsync<T>(ClayDataQuery state, ClayDataQuery query,
        Func<int, string, int, int, CancellationToken, Task<LocationGridPage<T>>> loader,
        Action<LocationGridPage<T>> assign)
    {
        if (_selected is null) return;
        CopyQuery(state, query);
        var order = state.BuildOrderBy(DefaultOrder<T>(), AllowedSort<T>());
        var result = await loader(_selected.Id, order, Math.Max(1, state.PageNumber), Math.Clamp(state.PageSize, 1, 100), _lifetime.Token);
        assign(result);
        state.TotalCount = result.TotalCount;
    }

    private static string DefaultOrder<T>() => typeof(T) == typeof(LocationNetworkRow) ? "Stack, Port, Id"
        : typeof(T) == typeof(LocationEquipmentRow) ? "Equipment, Id"
        : typeof(T) == typeof(LocationEmployeeRow) ? "Employee, Id"
        : typeof(T) == typeof(LocationPersonRow) ? "Company, Id"
        : "SocketName, Id";

    private static HashSet<string> AllowedSort<T>() => typeof(T) == typeof(LocationNetworkRow)
        ? ["Id", "Stack", "Port", "SocketName", "Connected", "Notes", "Employee", "ChangedByName", "ChangedAt"]
        : typeof(T) == typeof(LocationEquipmentRow) ? ["Id", "Equipment", "NetworkName", "LocationNotes", "Employee", "IsIt"]
        : typeof(T) == typeof(LocationEmployeeRow) ? ["Id", "Employee", "State", "DefaultPrinter"]
        : typeof(T) == typeof(LocationPersonRow) ? ["Id", "Company"]
        : ["Id", "SocketName", "IsActive", "Notes", "PhoneNumber", "ChangedByName", "ChangedAt"];

    private static ClayDataQuery NewQuery(ClayDataQuery source) => new()
    {
        PageNumber = 1, PageSize = source.PageSize,
    };

    private static void CopyQuery(ClayDataQuery target, ClayDataQuery query)
    {
        target.SearchText = query.SearchText;
        target.SortColumns = query.SortColumns;
        target.PageNumber = query.PageNumber;
        target.PageSize = query.PageSize;
        target.CompositeFilter = query.CompositeFilter;
    }

    private static ClayGridOptions DetailOptions(string id, int size, string empty, bool pagination = false) => new()
    {
        Id = id, PageSize = size, ShowToolbar = false, ShowHeader = true, ShowAddButton = false,
        ShowPagination = pagination, AutoHeight = true, EmptyText = empty, AllowColumnReorder = false,
        ShowColumnSettings = false, EnableValueFilter = false, ColumnMenuMode = ColumnMenuMode.Hidden,
        Breakpoint = Breakpoint.None,
    };

    private string? CardUrl(string key, int? id)
    {
        if (id is not > 0) return null;
        var link = InventoryMenuUrlBuilder.BuildCardLink("@" + key, id.Value.ToString(CultureInfo.InvariantCulture), Configuration, Navigation.Uri);
        return link.Error is null ? link.Href : null;
    }

    private async Task OpenCardAsync(string key, int? id, string windowKey)
    {
        var url = CardUrl(key, id);
        if (url is null)
        {
            _message = "Адрес карточки не настроен.";
            return;
        }
        if (!await Windows.OpenAsync(url, $"{windowKey}:{id}", _lifetime.Token))
            _message = "Браузер заблокировал открытие карточки.";
    }

    private Task OpenTreeFilterAsync() => _tree?.OpenFilterDialogAsync() ?? Task.CompletedTask;
    private Task ClearTreeFilterAsync() => _tree?.ClearFilterAsync() ?? Task.CompletedTask;

    private async Task ReloadTreeAsync()
    {
        if (_tree is IClayTreeView tree) await tree.ReloadAsync();
        if (_selected is { } selected) await LoadLocationAsync(selected.Id, ++_generation);
    }

    private async Task ResetViewAsync()
    {
        ResetDetails();
        _viewState = null;
        await LocationSearchData.SaveViewStateAsync(Db, _clid, new(null, null), _lifetime.Token);
    }

    private void ResetDetails()
    {
        _selected = null;
        _printer = null;
        _sockets = EmptySockets;
        _network = EmptyNetwork;
        _employees = EmptyEmployees;
        _equipment = EmptyEquipment;
        _persons = EmptyPersons;
    }

    private static int NodeInt(ClayTreeNode node, string key) => node.Raw.TryGetValue(key, out var value) && value is not null
        ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;

    private static string NodeTitle(ClayTreeNode node) => node.Raw.TryGetValue("LocationPath", out var path)
        ? path?.ToString() ?? node.Text : node.Text;

    private static string NodeClass(ClayTreeNode node) => "locations-tree-node" +
        (node.Raw.TryGetValue("Closed", out var closed) && Convert.ToBoolean(closed) ? " locations-tree-node--closed" : "");

    private static string? NodeIcon(ClayTreeNode node) => NodeInt(node, "WorkPlace") switch
    {
        1 => Icons.Material.Filled.Computer,
        2 => Icons.Material.Filled.Hotel,
        3 => Icons.Material.Filled.Build,
        4 => Icons.Material.Filled.Storefront,
        5 => Icons.Material.Filled.Groups,
        _ => NodeInt(node, "Office") == 3 ? Icons.Material.Filled.Dns : null,
    };

    private static string ConnectedText(string connected) => string.IsNullOrWhiteSpace(connected) ? "" : $" ({connected})";

    Task<ClayTreeState?> IClayTreeStateStore.LoadAsync(string treeId, CancellationToken ct) =>
        Task.FromResult(_viewState is null ? null : new ClayTreeState
        {
            LastExpandedId = _viewState.Anchor?.ToString(CultureInfo.InvariantCulture),
            SelectedIds = _viewState.Selected is int selected
                ? [selected.ToString(CultureInfo.InvariantCulture)] : [],
        });

    async Task IClayTreeStateStore.SaveAsync(string treeId, ClayTreeState state, CancellationToken ct)
    {
        if (_total.HasValue || _disposed) return;
        _viewState = new(
            int.TryParse(state.LastExpandedId, out var anchor) ? anchor : null,
            int.TryParse(state.SelectedIds.FirstOrDefault(), out var selected) ? selected : null);
        await LocationSearchData.SaveViewStateAsync(Db, _clid, _viewState, ct);
    }

    private bool IsCurrent(long generation) => !_disposed && generation == _generation;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _lifetime.CancelAsync();
        _lifetime.Dispose();
    }
}
