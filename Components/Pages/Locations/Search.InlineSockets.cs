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
    private LocationSocketDraft _inlineSocketDraft = new() { IsActive = true };
    private string? _inlineSocketFocusSelector;
    private bool _inlineSocketSaving;

    [Inject] private ISnackbar Snackbar { get; set; } = null!;

    private IReadOnlyList<LocationSocketRow> SocketRows => _inlineSocketRow is not null
        ? [.. _sockets.Rows, _inlineSocketRow]
        : _sockets.Rows;

    private bool IsInlineSocket(LocationSocketRow row) => ReferenceEquals(row, _inlineSocketRow);

    private bool CanEditDraft(long version, LocationSocketDraft draft) =>
        !_inlineSocketSaving && _canUpdate && PanelCurrent(version) && _inlineSocketRow is not null &&
        ReferenceEquals(draft, _inlineSocketDraft) && _selected?.Id == draft.LocationId;

    private bool IsInlineSocketModified => _inlineSocketRow is not null &&
        (!string.IsNullOrEmpty(_inlineSocketDraft.Name) || !string.IsNullOrEmpty(_inlineSocketDraft.Notes) ||
         !_inlineSocketDraft.IsActive);

    private Task AddInlineSocket()
    {
        if (!_canUpdate || _inlineSocketRow is not null || _selected is null ||
            !Available(_socketQuery)) return Task.CompletedTask;
        _socketOptions.ShowAddButton = false;
        _inlineSocketRow = new LocationSocketRow { IsActive = true };
        _inlineSocketDraft = new LocationSocketDraft { LocationId = _selected.Id, IsActive = true };
        _inlineSocketFocusSelector = "#inline-socket-name input";
        return Task.CompletedTask;
    }

    private async Task OpenSocketAsync(LocationSocketRow row)
    {
        if (!_canUpdate || !SocketCurrent(row)) return;
        var generation = _generation;
        await EnsureRefreshRegistrationAsync();
        if (!PanelCurrent(generation) || !SocketCurrent(row)) return;
        var route = $"SocketForm?id={row.Id}&gridid=location-sockets";
        if (!await Windows.OpenAsync(Navigation.ToAbsoluteUri(route).AbsoluteUri,
                $"socket-form:{row.Id}", _lifetime.Token))
            _message = "Браузер заблокировал окно розетки.";
    }

    private void CancelInlineSocket()
    {
        if (_inlineSocketSaving) return;
        DiscardInlineSocket();
        _inlineSocketFocusSelector = ".clay-grid-service-add";
    }

    private void DiscardInlineSocket()
    {
        _inlineSocketRow = null;
        _socketOptions.ShowAddButton = _canUpdate;
        _inlineSocketFocusSelector = null;
    }

    private async Task SaveInlineSocketAsync()
    {
        if (_inlineSocketRow is null || _inlineSocketSaving || !_canUpdate ||
            !PanelCurrent(_detailsGeneration) || _selected?.Id != _inlineSocketDraft.LocationId) return;
        var inlineRow = _inlineSocketRow;
        var locationId = _inlineSocketDraft.LocationId;
        var generation = _generation;
        try
        {
            var snapshot = new LocationSocketDraft
            {
                LocationId = locationId,
                Name = LocationSocketRules.NormalizeName(_inlineSocketDraft.Name),
                Notes = _inlineSocketDraft.Notes,
                IsActive = _inlineSocketDraft.IsActive
            };
            _inlineSocketSaving = true;
            _inlineSocketNameOptions.Disabled = _inlineSocketNotesOptions.Disabled = true;
            _message = null;
            await LocationSocketData.SaveAsync(Db, null, snapshot, _lifetime.Token);
            if (ReferenceEquals(_inlineSocketRow, inlineRow))
                _inlineSocketRow = null;
            if (generation == _generation && _selected?.Id == locationId)
            {
                await LoadSocketsAsync(NewQuery(_socketQuery));
                if (_inlineSocketRow is null && PanelCurrent(generation))
                    await AddInlineSocket();
            }
            Snackbar.Add("Розетка сохранена.", Severity.Success);
        }
        catch (LocationRuleException ex)
        {
            if (PanelCurrent(generation)) _message = ex.Message;
        }
        catch (SqlException)
        {
            if (PanelCurrent(generation)) _message = "Не удалось сохранить розетку. Проверьте сведения об ошибке SQL.";
        }
        finally
        {
            _inlineSocketSaving = false;
            _inlineSocketNameOptions.Disabled = _inlineSocketNotesOptions.Disabled = false;
            if (!_disposed) await InvokeAsync(StateHasChanged);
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
