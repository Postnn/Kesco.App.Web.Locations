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
    private readonly ClayToolbarButtonOptions _okOptions = new()
    {
        Text = "OK", Icon = Icons.Material.Filled.Check, Color = Color.Primary, Variant = Variant.Filled,
    };
    private readonly ClayToolbarButtonOptions _refreshOptions = new() { Text = "Обновить", Icon = Icons.Material.Filled.Refresh };
    private readonly ClayToolbarButtonOptions _cancelOptions = new() { Text = "Отмена", Icon = Icons.Material.Filled.Close };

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
    [Inject] private IDialogService DialogService { get; set; } = null!;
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

    private async Task LoadAsync()
    {
        _loading = true;
        _message = null;
        try
        {
            if (Id > 0)
            {
                _model = await LocationSearchData.ReadLocationAsync(Db, Id, _lifetime.Token);
                if (_model is null)
                {
                    _message = "Расположение не найдено.";
                    return;
                }
                _name = _originalName = _model.Name;
                _parentPath = _model.LocationPath;
            }
            else
            {
                _model = null;
                _name = _originalName = string.Empty;
                if (ParentId is > 0)
                {
                    var parent = await LocationSearchData.ReadLocationAsync(Db, ParentId.Value, _lifetime.Token);
                    if (parent is null)
                    {
                        _message = "Родительское расположение не найдено. Обновите дерево.";
                        return;
                    }
                    _parentPath = parent.LocationPath;
                }
                else
                {
                    _parentPath = "Расположения";
                }
            }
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

    private async Task SaveAsync()
    {
        if (_loading || _saving || !_loaded) return;
        try
        {
            var normalized = LocationNameRules.Normalize(_name);
            _saving = true;
            _message = null;
            if (_model is not null)
                await LocationWriteData.RenameAsync(Db, _model, normalized, _lifetime.Token);
            else
                await LocationWriteData.CreateAsync(Db, ParentId, normalized, _lifetime.Token);
            _originalName = normalized;
            _name = normalized;
            await JS.InvokeVoidAsync("clayModelEquipmentForm.refreshOpener", _lifetime.Token);
            await JS.InvokeVoidAsync("clayModelEquipmentForm.close", _lifetime.Token);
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
    }

    private async Task CancelAsync()
    {
        if (IsModified)
        {
            const string title = "Отмена изменений";
            var dialog = await DialogService.ShowExAsync<ConfirmDialog>(title, new DialogParameters
            {
                { nameof(ConfirmDialog.Title), title },
                { nameof(ConfirmDialog.Message), "Закрыть без сохранения изменений?" },
                { nameof(ConfirmDialog.ConfirmText), "Закрыть без сохранения" },
                { nameof(ConfirmDialog.CancelText), "Продолжить редактирование" },
            }, new DialogOptionsEx { DragMode = MudDialogDragMode.Simple });
            var result = await dialog.Result;
            if (result is null || result.Canceled) return;
        }
        await JS.InvokeVoidAsync("clayModelEquipmentForm.close", _lifetime.Token);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _lifetime.CancelAsync();
        _lifetime.Dispose();
    }
}
