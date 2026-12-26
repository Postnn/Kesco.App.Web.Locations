using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Menu.Queries;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.SqlClient;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

/// <summary>Создание и переименование расположения без дублирования прав SQL-триггеров.</summary>
public partial class LocationForm : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ClayEntityFormOptions _formOptions = new() { Class = "location-form", MaxWidth = "100%" };
    private readonly ClayTextBoxOptions _nameOptions = new()
    {
        Label = "Расположение", Required = true, RequiredError = "Укажите наименование расположения", MaxLength = 50,
    };

    private LocationDetails? _model;
    private string _name = string.Empty;
    private string _originalName = string.Empty;
    private string _parentPath = "Расположения";
    private string? _message;
    private bool _loading = true;
    private bool _saving;
    private bool _loaded;
    private bool _disposed;

    /// <summary>Код существующего расположения или 0 для новой записи.</summary>
    [SupplyParameterFromQuery(Name = "id")] public int Id { get; set; }
    /// <summary>Код родительского расположения.</summary>
    [SupplyParameterFromQuery(Name = "parentid")] public int? ParentId { get; set; }
    /// <summary>Совместимый идентификатор родительской страницы.</summary>
    [SupplyParameterFromQuery(Name = "idpp")] public string? ParentPageId { get; set; }
    /// <summary>Совместимый идентификатор дерева.</summary>
    [SupplyParameterFromQuery(Name = "treeviewid")] public string? TreeViewId { get; set; }

    [Inject] private DbManager Db { get; set; } = null!;
    [Inject] private IConfiguration Configuration { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    private bool IsModified => _loaded && !string.Equals(_name, _originalName, StringComparison.Ordinal);
    private string? ChangedByUrl => _model?.ChangedBy is > 0
        ? InventoryMenuUrlBuilder.BuildCardLink("@URI_user_form", _model.ChangedBy.Value.ToString(), Configuration,
            Navigation.BaseUri).Href
        : null;

    [Inject] private NavigationManager Navigation { get; set; } = null!;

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
                var fresh = await LocationSearchData.ReadLocationAsync(Db, Id, _lifetime.Token);
                if (fresh is null)
                {
                    _message = "Расположение не найдено.";
                    return;
                }
                if (!Current()) return;
                _model = fresh;
                _name = _originalName = _model.Name;
                _parentPath = _model.LocationPath;
            }
            else
            {
                _model = null;
                if (ParentId is > 0)
                {
                    var parent = await LocationSearchData.ReadLocationAsync(Db, ParentId.Value, _lifetime.Token);
                    if (parent is null)
                    {
                        _message = "Родительское расположение не найдено. Обновите дерево.";
                        return;
                    }
                    if (!Current()) return;
                    _parentPath = parent.LocationPath;
                }
                else
                {
                    _parentPath = "Расположения";
                }
            }
            if (Id <= 0) _name = _originalName = string.Empty;
            _loaded = true;
        }
        catch (SqlException)
        {
            _message = "Не удалось загрузить расположение. Повторите попытку.";
        }
        finally
        {
            _loading = false;
            await InvokeAsync(StateHasChanged);
        }
    }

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

    private async Task<bool> SaveAsync()
    {
        if (_loading || _saving || !_loaded) return false;
        try
        {
            var submitted = _name;
            var normalized = LocationNameRules.Normalize(submitted);
            // Корень из поиска приходит как 0, в таблице и в снимке для UPDATE он равен NULL.
            var parent = ParentId is > 0 ? ParentId : null;
            _saving = true;
            _message = null;
            if (_model is not null)
                await LocationWriteData.RenameAsync(Db, _model, normalized, _lifetime.Token);
            else
            {
                Id = await LocationWriteData.CreateAsync(Db, parent, normalized, _lifetime.Token);
                _newKey = true;
            }
            _originalName = normalized;
            _model ??= new LocationDetails { Id=Id, ParentId=parent, LocationPath=_parentPath };
            _model.Name=normalized;
            if (_name==submitted) _name=normalized;
            try { await JS.InvokeVoidAsync("clayModelEquipmentForm.refreshOpener", _lifetime.Token); }
            catch (JSException) { _message = "Запись сохранена. Обновите родительское окно."; }
            if (IsModified)
            {
                if (_newKey)
                {
                    _newKey=false;
                    Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("id", Id), replace:true);
                }
                _message="Расположение сохранено. Более позднее название осталось в форме.";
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
            _message = "Не удалось сохранить расположение. Проверьте сведения об ошибке SQL.";
        }
        finally
        {
            _saving = false;
            await InvokeAsync(StateHasChanged);
        }
        return false;
    }

    private async Task CloseLocationAsync()
    {
        if (!_loading && !_saving) await JS.InvokeVoidAsync("clayModelEquipmentForm.close", _lifetime.Token);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _lifetime.CancelAsync();
        _lifetime.Dispose();
    }
}
