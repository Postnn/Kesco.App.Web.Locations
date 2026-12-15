using System.Globalization;
using Clayzor.Lib.Entities;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Dapper;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Menu.Queries;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Рабочее место «Расположения и розетки»: дерево и связанные секции.</summary>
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
    private readonly ClayFilterGroupNode _equipmentDefaultFilter = new()
    {
        Nodes = { new ValueFilter { Column = "IsIt", Values = [true] } },
    };
    private readonly ClayDataQuery _equipmentQuery = new()
    {
        PageSize = 50,
        CompositeFilter = new ClayFilterGroupNode
        {
            Nodes = { new ValueFilter { Column = "IsIt", Values = [true] } },
        },
    };
    private readonly ClayDataQuery _personQuery = new() { PageSize = 100 };
    private readonly ClayGridOptions _socketOptions = DetailOptions("location-sockets", 100, "На данном расположении нет розеток");
    private readonly ClayGridOptions _networkOptions = DetailOptions("location-network", 60, "Нет данных", pagination: true, valueFilter: true);
    private readonly ClayGridOptions _employeeOptions = DetailOptions("location-employees", 100, "Сотрудники не найдены", valueFilter: true);
    private readonly ClayGridOptions _equipmentOptions = DetailOptions("location-equipment", 50, "На данном расположении нет оборудования", pagination: true, valueFilter: true);
    private readonly ClayGridOptions _personOptions = DetailOptions("location-persons", 100, " ");
    private readonly ClaySelectOptions _territoryOptions = new()
    {
        Label = "Территории", AutoSelectSingle = true, AlwaysShowAdvancedSearch = true, AdvanceFocusOnSelection = true,
    };
    private readonly ClayToolbarButtonOptions _cancelOptions = new() { Text = "Отмена", Icon = Icons.Material.Filled.Close };
    private readonly ClayToolbarButtonOptions _selectLocationOptions = new()
    {
        Text = "Выбрать", Icon = Icons.Material.Filled.Check, Color = Color.Primary, Variant = Variant.Filled,
    };
    private readonly string _registrationId = Guid.NewGuid().ToString("N");

    private ClayTreeView? _tree;
    private ClayTreeOptions? _treeOptions;
    private LocationTreeSource? _source;
    private LocationDetails? _selected;
    private ClayTreeNode? _currentNode;
    private LocationNearestPrinter? _printer;
    private LocationViewState? _viewState;
    private Employee? CurrentUser { get; set; }
    private LocationGridPage<LocationSocketRow> _sockets = EmptySockets;
    private LocationGridPage<LocationNetworkRow> _network = EmptyNetwork;
    private IReadOnlyDictionary<string, int> _connectedEquipment = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private LocationGridPage<LocationEmployeeRow> _employees = EmptyEmployees;
    private LocationGridPage<LocationEquipmentRow> _equipment = EmptyEquipment;
    private LocationGridPage<LocationPersonRow> _persons = EmptyPersons;
    private ClayGrid<LocationEquipmentRow>? _equipmentGrid;
    private bool _equipmentFilterDefaultPending = true;
    private int? _total;
    private int _clid;
    private long _generation;
    private bool _loading = true;
    private bool _disposed;
    private bool _canUpdate;
    private bool _refreshRegistered;
    private bool _returnAllowed;
    private bool _restoringSocketSelection;
    private DotNetObjectReference<Search>? _reference;
    private string? _message;

    /// <summary>Начальный код расположения или розетки.</summary>
    [SupplyParameterFromQuery(Name = "id")] public string? Id { get; set; }
    /// <summary>Старый псевдоним кода расположения.</summary>
    [SupplyParameterFromQuery(Name = "idloc")] public string? IdLocation { get; set; }
    /// <summary>Признак выбора по коду розетки.</summary>
    [SupplyParameterFromQuery(Name = "socket")] public string? Socket { get; set; }
    /// <summary>Код клиентской настройки.</summary>
    [SupplyParameterFromQuery(Name = "CLID")] public string? ClientId { get; set; }
    /// <summary>Режим одиночного возврата в вызывающий контрол.</summary>
    [SupplyParameterFromQuery(Name = "return")] public string? ReturnMode { get; set; }
    /// <summary>Ограничение рабочих мест для возврата расположения.</summary>
    [SupplyParameterFromQuery(Name = "workplace")] public string? WorkPlaceQuery { get; set; }
    /// <summary>Корреляция ожидающего общего окна выбора.</summary>
    [SupplyParameterFromQuery(Name = "requestId")] public string? RequestId { get; set; }
    /// <summary>Ожидаемый origin окна выбора.</summary>
    [SupplyParameterFromQuery(Name = "returnOrigin")] public string? ReturnOrigin { get; set; }

    [Inject] private DbManager Db { get; set; } = null!;
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private IConfiguration Configuration { get; set; } = null!;
    [Inject] private ClayFormWindowService Windows { get; set; } = null!;
    [Inject] private ILogger<LocationTreeSource> TreeLogger { get; set; } = null!;
    [Inject] private ILogger<Search> Logger { get; set; } = null!;
    [Inject] private IDialogService DialogService { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private Clayzor.Lib.Web.DBSelect.Locations.LocationTerritorySelectDataSource TerritorySource { get; set; } = null!;
    [Inject] private ClaySelectAdvancedSearchService AdvancedSearch { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            if (_currentNode is null && _selected is { } current)
                _currentNode = _tree?.FindById(current.Id.ToString(CultureInfo.InvariantCulture));
            if (_equipmentFilterDefaultPending && _equipmentGrid is not null)
            {
                _equipmentFilterDefaultPending = false;
                _equipmentGrid.RestoreFilter(_equipmentDefaultFilter);
            }
            await FocusInlineSocketAsync();
            return;
        }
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
            if (ReturnMode is not null &&
                (ReturnMode != "1" || !LocationSearchRoutes.IsLocalReturn(RequestId, ReturnOrigin, Navigation.BaseUri)))
            {
                _message = "Не подтверждён запрос окна выбора. Вернитесь в вызывающую форму.";
                return;
            }
            _returnAllowed = ReturnMode is null || ReturnMode == "1";
            var identity = (await Authentication.GetAuthenticationStateAsync()).User.Identity;
            CurrentUser = await Employee.GetCurrentWithRolesAsync(Db,
                identity?.IsAuthenticated == true ? identity.Name : null, _lifetime.Token);
            if (CurrentUser is null)
            {
                _message = "Не удалось подтвердить текущего сотрудника.";
                return;
            }
            _viewState = await LocationSearchData.LoadViewStateAsync(Db, _clid, _lifetime.Token);
            _canUpdate = (await LocationWriteData.ReadAccessAsync(Db, _lifetime.Token)).CanUpdate;
            _territoryOptions.Disabled = !_canUpdate;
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
        HierarchyMode = ClayTreeHierarchyMode.NestedSet,
        EnableDragDrop = _canUpdate && ReturnMode is null,
        ReparentNodeAsync = ReparentLocationAsync,
        ReorderNodeAsync = ReorderLocationAsync,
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
        CustomMenuItems = BuildTreeActions(),
    };

    private IReadOnlyList<ClayTreeMenuItem> BuildTreeActions()
    {
        if (ReturnMode is not null)
        {
            if (!_returnAllowed || Socket == "1") return [];
            return [new() { Label = "Выбрать значение", Icon = Icons.Material.Filled.Check, OnExecute = ReturnLocationAsync }];
        }
        if (!_canUpdate) return [];
        return
        [
            new() { Label = "Добавить дочернюю", Icon = Icons.Material.Filled.Add, OnExecute = OpenNewLocationAsync },
            new() { Label = "Редактировать", Icon = Icons.Material.Filled.Edit, OnExecute = OpenLocationAsync },
            new()
            {
                Label = "Закрыть", Icon = Icons.Material.Filled.Lock,
                GetLabel = node => NodeBool(node, "Closed") ? "Открыть" : "Закрыть",
                GetIcon = node => NodeBool(node, "Closed") ? Icons.Material.Filled.LockOpen : Icons.Material.Filled.Lock,
                OnExecute = ToggleLocationClosedAsync,
            },
        ];
    }

    private async Task<bool> ReparentLocationAsync(ClayTreeNode node, ClayTreeNode? parent)
    {
        if (_total.HasValue)
        {
            _message = "Перед перемещением расположения удалите фильтр дерева.";
            return false;
        }
        if (node.RawId is not int id || parent is not null && parent.RawId is not int)
        {
            _message = "Не удалось определить новое родительское расположение.";
            return false;
        }
        try
        {
            return await LocationWriteData.ReparentAsync(Db, id, parent?.RawId as int?, _lifetime.Token);
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
            return false;
        }
    }

    private async Task<bool> ReorderLocationAsync(ClayTreeNode node, long newLeft)
    {
        if (_total.HasValue)
        {
            _message = "Перед изменением порядка удалите фильтр дерева.";
            return false;
        }
        if (node.RawId is not int id) return false;
        try
        {
            return await LocationWriteData.ReorderAsync(Db, id, newLeft, _lifetime.Token);
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
            return false;
        }
    }

    private Task OpenSelectedLocationAsync() => OpenNewLocationAsync(_currentNode);

    private async Task OpenNewLocationAsync(ClayTreeNode? node)
    {
        var parentId = node?.RawId as int?;
        await EnsureRefreshRegistrationAsync();
        var route = $"LocationForm?id=0&parentid={parentId ?? 0}&treeviewid=locations-search";
        if (!await Windows.OpenAsync(Navigation.ToAbsoluteUri(route).AbsoluteUri,
                $"location-create:{parentId ?? 0}", _lifetime.Token))
            _message = "Браузер заблокировал окно расположения.";
    }

    private async Task OpenLocationAsync(ClayTreeNode node)
    {
        if (node.RawId is not int id || id <= 0) return;
        await EnsureRefreshRegistrationAsync();
        if (!await Windows.OpenAsync(Navigation.ToAbsoluteUri($"LocationForm?id={id}&treeviewid=locations-search").AbsoluteUri,
                $"location-form:{id}", _lifetime.Token))
            _message = "Браузер заблокировал окно расположения.";
    }

    private async Task DeleteSocketAsync(LocationSocketRow row)
    {
        if (!_canUpdate) return;
        const string title = "Удаление розетки";
        var dialog = await DialogService.ShowExAsync<ConfirmDialog>(title, new DialogParameters
        {
            { nameof(ConfirmDialog.Title), title },
            { nameof(ConfirmDialog.Message), $"Удалить розетку «{row.SocketName}»?" },
            { nameof(ConfirmDialog.ConfirmText), "Удалить" },
            { nameof(ConfirmDialog.CancelText), "Отмена" },
        }, new DialogOptionsEx { DragMode = MudDialogDragMode.Simple });
        var result = await dialog.Result;
        if (result is null || result.Canceled) return;
        try
        {
            await LocationSocketData.DeleteAsync(Db, row.Id, _lifetime.Token);
            await ReloadTreeAsync();
            _inlineSocketFocusSelector = _sockets.TotalCount == 0 ? ".clay-grid-service-add" : "[data-socket-edit] button";
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _message = "Не удалось удалить розетку.";
        }
    }

    private bool CanReturnSocket(LocationSocketRow row) => _returnAllowed && ReturnMode == "1" && Socket == "1" &&
        row.PhoneId is null && row.NetworkId is null;

    private async Task ReturnSocketAsync(LocationSocketRow row)
    {
        if (!CanReturnSocket(row) || !await LocationSocketData.CanChooseAsync(Db, row.Id, _lifetime.Token))
        {
            _message = "Подключённую розетку нельзя выбрать.";
            return;
        }
        if (!await JS.InvokeAsync<bool>("claySelectAdvancedSearch.returnValue", _lifetime.Token, RequestId, row.Id))
            _message = "Не удалось вернуть розетку в вызывающее окно.";
    }

    private Task ReturnSelectedLocationAsync() => _currentNode is { } node ? ReturnLocationAsync(node) : Task.CompletedTask;

    private async Task ReturnLocationAsync(ClayTreeNode node)
    {
        if (node.RawId is not int id || id <= 0 || !LocationSearchRoutes.CanReturnLocation(id, NodeInt(node, "WorkPlace"), WorkPlaceQuery))
        {
            _message = "Это расположение нельзя выбрать для текущего вызова.";
            return;
        }
        var current = await LocationSearchData.ReadLocationAsync(Db, id, _lifetime.Token);
        if (current is null || !LocationSearchRoutes.CanReturnLocation(current.Id, current.WorkPlace, WorkPlaceQuery))
        {
            _message = "Расположение больше недоступно для выбора.";
            return;
        }
        if (!await JS.InvokeAsync<bool>("claySelectAdvancedSearch.returnValue", _lifetime.Token, RequestId, id))
            _message = "Не удалось вернуть расположение в вызывающее окно.";
    }

    private async Task CloseAsync() => await JS.InvokeVoidAsync("clayModelEquipmentForm.close", _lifetime.Token);

    private async Task ToggleLocationClosedAsync(ClayTreeNode node)
    {
        if (node.RawId is not int id || id <= 0) return;
        var closed = !NodeBool(node, "Closed");
        const string title = "Изменение состояния расположения";
        var dialog = await DialogService.ShowExAsync<ConfirmDialog>(title, new DialogParameters
        {
            { nameof(ConfirmDialog.Title), title },
            { nameof(ConfirmDialog.Message), closed ? "Закрыть расположение?" : "Открыть расположение?" },
            { nameof(ConfirmDialog.ConfirmText), closed ? "Закрыть" : "Открыть" },
            { nameof(ConfirmDialog.CancelText), "Отмена" },
        }, new DialogOptionsEx { DragMode = MudDialogDragMode.Simple });
        var result = await dialog.Result;
        if (result is null || result.Canceled) return;
        try
        {
            await LocationWriteData.SetClosedAsync(Db, id, closed, _lifetime.Token);
            await ReloadTreeAsync();
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _message = "Не удалось изменить состояние расположения.";
        }
    }

    private async Task EnsureRefreshRegistrationAsync()
    {
        if (_refreshRegistered || _disposed) return;
        await JS.InvokeVoidAsync("clayFormWindow.registerRefresh", _lifetime.Token, _registrationId,
            _reference ??= DotNetObjectReference.Create(this));
        _refreshRegistered = true;
    }

    /// <summary>Обновляет дерево и сведения после сохранения дочерней формы.</summary>
    [JSInvokable]
    public Task RefreshFromChildAsync() => InvokeAsync(async () =>
    {
        await ReloadTreeAsync();
        await InvokeAsync(StateHasChanged);
    });

    private async Task SelectNodeAsync(ClayTreeNode node)
    {
        if (_restoringSocketSelection || node.RawId is not int id || id <= 0) return;
        if (_currentNode?.RawId is int currentId && currentId == id) return;
        if (_inlineSocketRow is not null)
        {
            if (_inlineSocketSaving || IsInlineSocketModified)
            {
                await RestoreSocketSelectionAsync();
                if (_inlineSocketSaving) return;
                var dialog = await DialogService.ShowExAsync<ClayEditorCancelDialog>("Несохранённые изменения",
                    new DialogParameters<ClayEditorCancelDialog>
                    {
                        { item => item.Message, "Сохранить новую розетку перед переходом на другое расположение?" },
                        { item => item.CloseText, "Не сохранять и перейти" },
                        { item => item.ResetText, "Сохранить" },
                    }, new DialogOptionsEx { DragMode = MudDialogDragMode.Simple, MaxWidth = MaxWidth.Small });
                if (await dialog.Result is not { Canceled: false, Data: ClayEditorCancelChoice choice } ||
                    choice == ClayEditorCancelChoice.Continue)
                    return;
                if (choice == ClayEditorCancelChoice.ResetAndStay)
                {
                    await SaveInlineSocketAsync();
                    return;
                }
                DiscardInlineSocket();
                if (_tree is not null)
                    await _tree.SelectNodeAsync(node);
                return;
            }
            DiscardInlineSocket();
        }
        _currentNode = node;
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

    private async Task RestoreSocketSelectionAsync()
    {
        if (_currentNode is null || _tree is null) return;
        _restoringSocketSelection = true;
        try { await _tree.SelectNodeAsync(_currentNode); }
        finally { _restoringSocketSelection = false; }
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
        if (string.IsNullOrWhiteSpace(location.LocationPath))
            location.LocationPath = location.Name;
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

    private async Task LoadSocketsAsync(ClayDataQuery query)
    {
        await LoadAsync(_socketQuery, query, (id, order, page, size, ct) =>
            LocationSearchData.ReadSocketsAsync(Db, id, order, page, size, ct), value => _sockets = value);
        _socketOptions.ShowAddButton = _canUpdate;
    }

    private async Task LoadNetworkAsync(ClayDataQuery query)
    {
        var generation = _generation;
        await LoadAsync(_networkQuery, query, (id, order, page, size, ct) =>
        {
            var parameters = new DynamicParameters();
            var where = ClayCompositeSqlBuilder.Build(query.CompositeFilter, parameters, AllowedSort<LocationNetworkRow>());
            return LocationSearchData.ReadNetworkAsync(Db, id, order, page, size, where, parameters, ct);
        }, value => _network = value);
        if (!IsCurrent(generation) || _selected is not { } selected) return;
        var links = _network.TotalCount == 0
            ? []
            : await LocationSearchData.ReadConnectedEquipmentAsync(Db, selected.Id, _lifetime.Token);
        if (!IsCurrent(generation) || _selected?.Id != selected.Id) return;
        _connectedEquipment = links.GroupBy(link => LocationNetworkConnections.Key(link.NetworkId, link.NetworkName))
            .ToDictionary(group => group.Key, group => group.First().EquipmentId, StringComparer.OrdinalIgnoreCase);
    }

    private Task LoadEmployeesAsync(ClayDataQuery query) => LoadAsync(_employeeQuery, query, (id, order, page, size, ct) =>
    {
        var parameters = new DynamicParameters();
        var where = ClayCompositeSqlBuilder.Build(query.CompositeFilter, parameters, AllowedSort<LocationEmployeeRow>());
        return LocationSearchData.ReadEmployeesAsync(Db, id, order, page, size, where, parameters, ct);
    }, value => _employees = value);

    private Task LoadEquipmentAsync(ClayDataQuery query) => LoadAsync(_equipmentQuery, query, (id, order, page, size, ct) =>
    {
        var parameters = new DynamicParameters();
        var where = ClayCompositeSqlBuilder.Build(query.CompositeFilter, parameters, AllowedSort<LocationEquipmentRow>());
        return LocationSearchData.ReadEquipmentAsync(Db, id, order, page, size, where, parameters, ct);
    }, value => _equipment = value);

    private Task LoadPersonsAsync(ClayDataQuery query) => LoadAsync(_personQuery, query, (id, order, page, size, ct) =>
        LocationSearchData.ReadPersonsAsync(Db, id, order, page, size, ct), value => _persons = value);

    private Task<DistinctValuesResult> ReadEmployeeValuesAsync(string column, ClayDataQuery query, int limit) =>
        ReadDetailValuesAsync(column, query, limit, equipment: false);

    private Task<DistinctValuesResult> ReadNetworkValuesAsync(string column, ClayDataQuery query, int limit) =>
        ReadDetailValuesAsync(column, query, limit, equipment: false, network: true);

    private Task<DistinctValuesResult> ReadEquipmentValuesAsync(string column, ClayDataQuery query, int limit) =>
        ReadDetailValuesAsync(column, query, limit, equipment: true);

    private async Task<DistinctValuesResult> ReadDetailValuesAsync(
        string column, ClayDataQuery query, int limit, bool equipment, bool network = false)
    {
        if (_selected is null) return new DistinctValuesResult();
        var parameters = new DynamicParameters();
        var filter = WithoutColumn(query.CompositeFilter, column);
        var where = network
            ? ClayCompositeSqlBuilder.Build(filter, parameters, AllowedSort<LocationNetworkRow>())
            : equipment
                ? ClayCompositeSqlBuilder.Build(filter, parameters, AllowedSort<LocationEquipmentRow>())
                : ClayCompositeSqlBuilder.Build(filter, parameters, AllowedSort<LocationEmployeeRow>());
        var raw = network
            ? await LocationSearchData.ReadNetworkDistinctValuesAsync(Db, _selected.Id, column, limit + 3, where, parameters, _lifetime.Token)
            : equipment
                ? await LocationSearchData.ReadEquipmentDistinctValuesAsync(Db, _selected.Id, column, limit + 3, where, parameters, _lifetime.Token)
                : await LocationSearchData.ReadEmployeeDistinctValuesAsync(Db, _selected.Id, column, limit + 3, where, parameters, _lifetime.Token);
        var values = raw.Where(value => value is not null && value is not "").ToArray();
        var capped = values.Length > limit;
        return new DistinctValuesResult
        {
            Values = capped ? [] : values,
            Capped = capped,
            HasBlanks = values.Length != raw.Count,
            TotalDistinct = capped ? 0 : values.Length,
        };
    }

    private static ClayFilterGroupNode? WithoutColumn(ClayFilterGroupNode? root, string column)
    {
        if (root is null) return null;
        var nodes = root.Nodes.Select(node => node is ClayFilterGroupNode group ? WithoutColumn(group, column) : node)
            .Where(node => node is not null && node switch
            {
                ColumnFilter condition => !string.Equals(condition.Column, column, StringComparison.OrdinalIgnoreCase),
                ValueFilter value => !string.Equals(value.Column, column, StringComparison.OrdinalIgnoreCase),
                _ => true,
            }).ToList();
        return nodes.Count == 0 ? null : new ClayFilterGroupNode { Logic = root.Logic, Nodes = nodes };
    }

    private async Task LoadAsync<T>(ClayDataQuery state, ClayDataQuery query,
        Func<int, string, int, int, CancellationToken, Task<LocationGridPage<T>>> loader,
        Action<LocationGridPage<T>> assign)
    {
        if (_selected is null) return;
        var generation = _generation;
        var locationId = _selected.Id;
        CopyQuery(state, query);
        var order = state.BuildOrderBy(DefaultOrder<T>(), AllowedSort<T>());
        var result = await loader(locationId, order, Math.Max(1, state.PageNumber), Math.Clamp(state.PageSize, 1, 100), _lifetime.Token);
        if (!IsCurrent(generation) || _selected?.Id != locationId) return;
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

    private static ClayGridOptions DetailOptions(string id, int size, string empty, bool pagination = false, bool valueFilter = false) => new()
    {
        Id = id, PageSize = size, ShowToolbar = false, ShowHeader = true, ShowAddButton = false,
        ShowPagination = pagination, AutoHeight = true, EmptyText = empty, AllowColumnReorder = false,
        ShowColumnSettings = false, EnableValueFilter = valueFilter, ColumnMenuMode = ColumnMenuMode.Hidden,
        FilterColumnTypes = new Dictionary<string, ColumnType> { ["IsIt"] = ColumnType.Boolean },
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

    private async Task OpenPrinterLocationAsync(int? id)
    {
        if (id is not > 0) return;
        var url = Navigation.ToAbsoluteUri($"Search?id={id.Value}").AbsoluteUri;
        if (!await Windows.OpenAsync(url, $"location-search:{id.Value}", _lifetime.Token))
            _message = "Браузер заблокировал открытие расположения принтера.";
    }

    private async Task ChangeWorkPlaceAsync(ТипыРабочихМест value)
    {
        if (_selected is null || !_canUpdate) return;
        var next = (ТипыРабочихМест)_selected.WorkPlace == value ? ТипыРабочихМест.Не_указано : value;
        try
        {
            await LocationWriteData.SetWorkPlaceAsync(Db, _selected.Id, next, _lifetime.Token);
            _selected.WorkPlace = (int)next;
            if (_currentNode is not null)
                _currentNode.SetRawValue(nameof(LocationDetails.WorkPlace), (int)next);
            _message = null;
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _message = "Не удалось изменить тип рабочего места.";
        }
        await InvokeAsync(StateHasChanged);
    }

    private async Task ChangeOfficeAsync(ТипыОфисов value)
    {
        if (_selected is null || !_canUpdate) return;
        var next = _selected.Office == (int)value ? ТипыОфисов.Не_указано : value;
        try
        {
            await LocationWriteData.SetOfficeAsync(Db, _selected.Id, next, _lifetime.Token);
            _selected.Office = (int)next;
            if (_currentNode is not null)
                _currentNode.SetRawValue(nameof(LocationDetails.Office), (int)next);
            _message = null;
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _message = "Не удалось изменить признак офиса.";
        }
        await InvokeAsync(StateHasChanged);
    }

    private async Task OnTerritoryChangedAsync(int? territoryId)
    {
        if (_selected is null || !_canUpdate) return;
        var previous = _selected.TerritoryId;
        try
        {
            await LocationWriteData.SetTerritoryAsync(Db, _selected.Id, territoryId, _lifetime.Token);
            _selected.TerritoryId = territoryId;
            _selected.TerritoryName = territoryId is null
                ? null
                : (await TerritorySource.GetByIdAsync(territoryId, _lifetime.Token))?.Name;
            _message = null;
        }
        catch (LocationRuleException ex)
        {
            _selected.TerritoryId = previous;
            _message = ex.Message;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            _selected.TerritoryId = previous;
            _message = "Не удалось изменить территорию расположения.";
        }
        await InvokeAsync(StateHasChanged);
    }

    private async Task<ClaySelectExternalResult<TerritorialEntityLookup, int?>?> SearchTerritoryAsync(
        ClaySelectAdvancedSearchContext context)
    {
        if (_selected is null || !_canUpdate) return null;
        var configured = Configuration["URI_area_search_tree"];
        if (string.IsNullOrWhiteSpace(configured) ||
            !Uri.TryCreate(Navigation.BaseUri, UriKind.Absolute, out var appBase) ||
            !Uri.TryCreate(appBase, configured, out var url))
        {
            _message = "Адрес расширенного поиска территорий не настроен.";
            return null;
        }
        var result = await AdvancedSearch.OpenAsync<TerritorialEntityLookup, int?>(url.AbsoluteUri, _lifetime.Token);
        if (result?.Value is int id)
            await OnTerritoryChangedAsync(id);
        return result;
    }

    private Task OpenTreeFilterAsync() => _tree?.OpenFilterDialogAsync() ?? Task.CompletedTask;
    private Task ClearTreeFilterAsync() => _tree?.ClearFilterAsync() ?? Task.CompletedTask;

    private async Task ReloadTreeAsync()
    {
        if (_tree is IClayTreeView tree) await tree.ReloadAsync();
        if (_selected is { } selected)
        {
            await LoadLocationAsync(selected.Id, ++_generation);
            _currentNode = _tree?.FindById(selected.Id.ToString(CultureInfo.InvariantCulture));
        }
    }

    private async Task ResetViewAsync()
    {
        DiscardInlineSocket();
        ResetDetails();
        _viewState = null;
        await LocationSearchData.SaveViewStateAsync(Db, _clid, new(null, null), _lifetime.Token);
    }

    private void ResetDetails()
    {
        _selected = null;
        _currentNode = null;
        _printer = null;
        _sockets = EmptySockets;
        _network = EmptyNetwork;
        _connectedEquipment = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _employees = EmptyEmployees;
        _equipment = EmptyEquipment;
        _persons = EmptyPersons;
    }

    private static int NodeInt(ClayTreeNode node, string key) => node.Raw.TryGetValue(key, out var value) && value is not null
        ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;

    private static bool NodeBool(ClayTreeNode node, string key) => node.Raw.TryGetValue(key, out var value) &&
        value is not null && Convert.ToBoolean(value, CultureInfo.InvariantCulture);

    private static string NodeTitle(ClayTreeNode node) => node.Raw.TryGetValue("LocationPath", out var path)
        ? path?.ToString() ?? node.Text : node.Text;

    private static string NodeClass(ClayTreeNode node) => "locations-tree-node" +
        (node.Raw.TryGetValue("Closed", out var closed) && Convert.ToBoolean(closed) ? " locations-tree-node--closed" : "");

    private string? IconUrl(string fileName) =>
        InventoryMenuUrlBuilder.ResolveIcon(fileName, Configuration["URI_styles"])
        ?? Navigation.ToAbsoluteUri($"styles/{fileName}").AbsoluteUri;

    private string? NodeIconUrl(ClayTreeNode node) => (ТипыРабочихМест)NodeInt(node, "WorkPlace") switch
    {
        ТипыРабочихМест.Компьютеризированное_рабочее_место =>
            IconUrl(NodeInt(node, "OrganizedWorkplace") == 0 ? "NotebookGrayed.GIF" : "Notebook.GIF"),
        ТипыРабочихМест.Номер_гостиницы => IconUrl("Bed.gif"),
        ТипыРабочихМест.Оборудование => IconUrl("service.gif"),
        ТипыРабочихМест.Склад_оборудования => IconUrl("Store.gif"),
        ТипыРабочихМест.Гостевое_рабочее_место => IconUrl("chat.png"),
        _ => null,
    };

    private static string NodeIconTitle(ClayTreeNode node) => (ТипыРабочихМест)NodeInt(node, "WorkPlace") switch
    {
        ТипыРабочихМест.Компьютеризированное_рабочее_место => NodeInt(node, "OrganizedWorkplace") == 0
            ? "Неорганизованное компьютеризированное рабочее место"
            : "Компьютеризированное рабочее место",
        ТипыРабочихМест.Номер_гостиницы => "Номер гостиницы",
        ТипыРабочихМест.Оборудование => "В расположении может находиться оборудование",
        ТипыРабочихМест.Склад_оборудования => "Склад оборудования",
        ТипыРабочихМест.Гостевое_рабочее_место => "Гостевое рабочее место, посменная работа",
        _ => "Расположение",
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
        if (_reference is not null)
        {
            try { await JS.InvokeVoidAsync("clayFormWindow.unregisterRefresh", _registrationId); }
            catch (JSDisconnectedException) { }
            _reference.Dispose();
        }
        _lifetime.Dispose();
    }
}
