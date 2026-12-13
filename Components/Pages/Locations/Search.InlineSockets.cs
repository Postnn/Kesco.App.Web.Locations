using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Data.SqlClient;
using Microsoft.JSInterop;
using MudBlazor;

namespace Kesco.App.Web.Locations.Components.Pages.Locations;

public partial class Search
{
    private readonly ClayTextBoxOptions _inlineSocketNameOptions = new()
    {
        MaxLength = 10, Required = true, RequiredError = "Укажите наименование розетки", Immediate = true,
    };
    private readonly ClayTextBoxOptions _inlineSocketNotesOptions = new() { MaxLength = 100, Immediate = true };
    private LocationSocketRow? _inlineSocketRow;
    private LocationSocketDetails? _inlineSocketOriginal;
    private LocationSocketDraft _inlineSocketDraft = new() { IsActive = true };
    private string? _inlineSocketFocusSelector;
    private bool _inlineSocketIsNew;
    private bool _inlineSocketSaving;

    [Inject] private ISnackbar Snackbar { get; set; } = null!;

    private IReadOnlyList<LocationSocketRow> SocketRows => _inlineSocketIsNew && _inlineSocketRow is not null
        ? [_inlineSocketRow, .. _sockets.Rows]
        : _sockets.Rows;

    private bool IsInlineSocket(LocationSocketRow row) => _inlineSocketRow is not null &&
        (_inlineSocketIsNew ? ReferenceEquals(row, _inlineSocketRow) : row.Id == _inlineSocketRow.Id);

    private Task AddInlineSocket()
    {
        if (!CanEditInlineSocket() || _selected is null) return Task.CompletedTask;
        _inlineSocketIsNew = true;
        _socketOptions.ShowAddButton = false;
        _inlineSocketOriginal = null;
        _inlineSocketRow = new LocationSocketRow { IsActive = true };
        _inlineSocketDraft = new LocationSocketDraft { LocationId = _selected.Id, IsActive = true };
        _inlineSocketFocusSelector = "#inline-socket-name input";
        return Task.CompletedTask;
    }

    private async Task EditInlineSocket(LocationSocketRow row)
    {
        if (!CanEditInlineSocket()) return;
        var original = await LocationSocketData.ReadSocketAsync(Db, row.Id, _lifetime.Token);
        if (original is null)
        {
            _message = "Розетка не найдена. Обновите список.";
            return;
        }
        _inlineSocketIsNew = false;
        _inlineSocketOriginal = original;
        _inlineSocketRow = row;
        _inlineSocketDraft = new LocationSocketDraft
        {
            Id = original.Id, LocationId = original.LocationId, Name = original.Name,
            IsActive = original.IsActive, Notes = original.Notes,
        };
        _inlineSocketFocusSelector = "#inline-socket-name input";
    }

    private bool CanEditInlineSocket()
    {
        if (!_canUpdate) return false;
        if (_inlineSocketRow is null) return true;
        _message = "Сначала сохраните или отмените редактирование розетки.";
        return false;
    }

    private void CancelInlineSocket()
    {
        if (_inlineSocketSaving) return;
        var id = _inlineSocketRow?.Id ?? 0;
        _inlineSocketRow = null;
        _inlineSocketOriginal = null;
        _inlineSocketIsNew = false;
        _socketOptions.ShowAddButton = _canUpdate && _sockets.TotalCount == 0;
        _inlineSocketFocusSelector = id > 0 ? $"[data-socket-edit='{id}'] button" : ".clay-grid-service-add";
    }

    private async Task SaveInlineSocketAsync()
    {
        if (_inlineSocketRow is null || _inlineSocketSaving) return;
        var id = _inlineSocketDraft.Id;
        var continueAdding = _inlineSocketIsNew;
        try
        {
            _inlineSocketDraft.Name = LocationSocketRules.NormalizeName(_inlineSocketDraft.Name);
            _inlineSocketSaving = true;
            _message = null;
            id = await LocationSocketData.SaveAsync(Db, _inlineSocketOriginal, _inlineSocketDraft, _lifetime.Token);
            _inlineSocketRow = null;
            _inlineSocketOriginal = null;
            _inlineSocketIsNew = false;
            await LoadSocketsAsync(NewQuery(_socketQuery));
            if (continueAdding)
                AddInlineSocket();
            else
                _inlineSocketFocusSelector = $"[data-socket-edit='{id}'] button";
            Snackbar.Add("Розетка сохранена.", Severity.Success);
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
            _inlineSocketSaving = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task HandleInlineSocketKeyDown(KeyboardEventArgs args)
    {
        if (_inlineSocketRow is null || _inlineSocketSaving) return;
        if (args.Key == "Escape")
            CancelInlineSocket();
        else if (args.Key == "Enter")
            await JS.InvokeVoidAsync("clayGridInline.focusNext", _lifetime.Token);
    }

    private async Task FocusInlineSocketAsync()
    {
        if (_inlineSocketFocusSelector is not { } selector || _disposed) return;
        _inlineSocketFocusSelector = null;
        await JS.InvokeVoidAsync("clayGridInline.focusFirst", _lifetime.Token, selector);
    }
}
