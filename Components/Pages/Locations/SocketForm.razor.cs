using System.Globalization;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Menu.Queries;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.SqlClient;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Создание и изменение розетки с атомарным перемещением.</summary>
public partial class SocketForm : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ClayEntityFormOptions _formOptions = new() { Class = "location-socket-form", MaxWidth = "100%" };
    private readonly ClayTextBoxOptions _nameOptions = new()
    {
        Label = "Розетка", LabelPlacement = ClayLabelPlacement.Left,
        Required = true, RequiredError = "Укажите наименование розетки", MaxLength = 10,
    };
    private readonly ClayFieldOptions _activeFieldOptions = new() { Label = "Работает", Placement = ClayLabelPlacement.Left };
    private readonly ClaySelectOptions _moveLocationOptions = new()
    {
        Label = "Переместить в", LabelPlacement = ClayLabelPlacement.Left,
        AutoSelectSingle = true, AlwaysShowAdvancedSearch = true, AdvanceFocusOnSelection = true,
    };
    private readonly ClayFieldOptions _connectionFieldOptions = new() { Label = "Подключено", Placement = ClayLabelPlacement.Left };
    private readonly ClayTextAreaOptions _notesOptions = new()
    {
        Label = "Примечание", LabelPlacement = ClayLabelPlacement.Left, MaxLength = 100, Lines = 3,
    };

    private LocationSocketDetails? _original;
    private LocationSocketRow? _connection;
    private LocationSocketDraft _draft = new() { IsActive = true };
    private string _originalName = string.Empty;
    private string _originalNotes = string.Empty;
    private string? _message;
    private bool _loading = true;
    private bool _saving;
    private bool _loaded;
    private bool _disposed;

    /// <summary>Код розетки или 0 для новой записи.</summary>
    [SupplyParameterFromQuery(Name = "id")] public int Id { get; set; }
    /// <summary>Текущее расположение розетки.</summary>
    [SupplyParameterFromQuery(Name = "locationid")] public int LocationId { get; set; }
    /// <summary>Совместимый идентификатор грида.</summary>
    [SupplyParameterFromQuery(Name = "gridid")] public string? GridId { get; set; }

    [Inject] private DbManager Db { get; set; } = null!;
    [Inject] private ISnackbar Snackbar { get; set; } = null!;
    [Inject] private IConfiguration Configuration { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ClayFormWindowService Windows { get; set; } = null!;
    [Inject] private Clayzor.Lib.Web.DBSelect.Locations.LocationMoveSelectDataSource MoveLocationSource { get; set; } = null!;
    [Inject] private ClaySelectAdvancedSearchService AdvancedSearch { get; set; } = null!;

    private bool IsModified => _loaded && (_draft.Name != _originalName || _draft.Notes != _originalNotes ||
        (_original?.IsActive ?? true) != _draft.IsActive || _draft.MoveLocationId is not null);
    private bool CanSave => IsModified && !_loading && !_saving && _loaded;
    private string? ChangedByUrl => _original?.ChangedBy is > 0
        ? InventoryMenuUrlBuilder.BuildCardLink("@URI_user_form", _original.ChangedBy.Value.ToString(CultureInfo.InvariantCulture),
            Configuration, Navigation.Uri).Href
        : null;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender) await LoadAsync();
    }

    private long _inputRevision;
    private void InputChanged() => _inputRevision++;

    private async Task LoadAsync()
    {
        if (_disposed || _loading && _loaded) return;
        var revision = _inputRevision;
        var owner = Navigation.Uri;
        bool Current() => !_disposed && revision == _inputRevision && owner == Navigation.Uri;
        _loading = true;
        _message = null;
        try
        {
            if (Id > 0)
            {
                var fresh = await LocationSocketData.ReadSocketAsync(Db, Id, _lifetime.Token);
                if (fresh is null)
                {
                    _message = "Розетка не найдена.";
                    return;
                }
                var connection = await LocationSocketData.ReadConnectionAsync(Db, Id, _lifetime.Token);
                if (!Current()) return;
                _original = fresh;
                _connection = connection;
                _draft = new LocationSocketDraft
                {
                    Id = _original.Id, LocationId = _original.LocationId,
                    Name = _original.Name, IsActive = _original.IsActive, Notes = _original.Notes,
                };
            }
            else
            {
                _original = null;
                _connection = null;
                if (LocationId <= 0 || await LocationSearchData.ReadLocationAsync(Db, LocationId, _lifetime.Token) is null)
                {
                    _message = "Расположение розетки не найдено.";
                    return;
                }
                if (!Current()) return;
                _draft = new LocationSocketDraft { LocationId = LocationId, IsActive = true };
            }
            _originalName = _draft.Name;
            _originalNotes = _draft.Notes;
            _loaded = true;
        }
        catch (SqlException)
        {
            _message = "Не удалось загрузить розетку. Повторите попытку.";
        }
        finally
        {
            _loading = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private void OnActiveChanged(bool? value) { InputChanged(); _draft.IsActive = value == true; }
    private void OnMoveLocationChanged(int? id) { InputChanged(); _draft.MoveLocationId = id; }

    private bool _newKey;

    private async Task ReloadEditorAsync()
    {
        if (_newKey)
        {
            _newKey = false;
            Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("id", Id), replace: true);
        }
        await LoadAsync();
    }

    private async Task<bool> SaveCoreAsync()
    {
        if (_loading || _saving || !_loaded) return false;
        try
        {
            var sent = _draft.Snapshot();
            var name = LocationSocketRules.NormalizeName(sent.Name);
            _saving = true;
            _message = null;
            var id = await LocationSocketData.SaveAsync(Db, _original, sent, _lifetime.Token);
            _newKey = Id != id;
            Id = id;
            _original = new LocationSocketDetails
            {
                Id=id, Name=name, Notes=sent.Notes, IsActive=sent.IsActive,
                LocationId=sent.MoveLocationId ?? sent.LocationId
            };
            _originalName=name;
            _originalNotes=sent.Notes;
            _draft.Id=id;
            _draft.LocationId=_original.LocationId;
            if (_draft.Name==sent.Name) _draft.Name=name;
            if (_draft.MoveLocationId==sent.MoveLocationId) _draft.MoveLocationId=null;
            try { await JS.InvokeVoidAsync("clayModelEquipmentForm.refreshOpener", _lifetime.Token); }
            catch (JSException) { _message = "Запись сохранена. Обновите родительское окно."; }
            if (IsModified)
            {
                if (_newKey)
                {
                    _newKey=false;
                    Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("id", Id), replace:true);
                }
                _message="Розетка сохранена. Более поздние изменения остались в форме.";
                return false;
            }
            return true;
        }
        catch (LocationRuleException ex)
        {
            _message = ex.Message;
        }
        catch (SqlException)
        {
            _message = "Не удалось сохранить розетку. Проверьте сведения об ошибке SQL.";
        }
        finally
        {
            _saving = false;
            await InvokeAsync(StateHasChanged);
        }
        return false;
    }

    private async Task<ClaySelectExternalResult<LocationLookup, int?>?> SearchLocationAsync(
        ClaySelectAdvancedSearchContext context)
    {
        var url = Navigation.ToAbsoluteUri("Search?return=1&workplace=0,1,2,3,4,5").AbsoluteUri;
        return await AdvancedSearch.OpenAsync<LocationLookup, int?>(url, _lifetime.Token);
    }

    private async Task CloseSocketAsync()
    {
        if (!_saving && !_loading) await JS.InvokeVoidAsync("clayModelEquipmentForm.close", _lifetime.Token);
    }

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

    private static string ConnectedText(string connected) => string.IsNullOrWhiteSpace(connected) ? "" : $" ({connected})";

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _lifetime.CancelAsync();
        _lifetime.Dispose();
    }
}
