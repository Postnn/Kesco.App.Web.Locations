using System.Security.Principal;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Locations.Components;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;
using MudBlazor.Services;

ClayCorporateCulture.Apply();

var builder = WebApplication.CreateBuilder(args);
var webConfigPath = Path.Combine(builder.Environment.ContentRootPath, "web.config");
builder.Configuration.AddWebConfig(webConfigPath);
builder.Configuration.AddWebConfigUriSettings(webConfigPath);
builder.Configuration["Sql:UseWindowsImpersonation"] = WebConfigExtensions.ReadAppSettingFromWebConfig("Sql:UseWindowsImpersonation")
    ?? builder.Configuration["Sql:UseWindowsImpersonation"];
var claySettings = builder.Configuration.BindClaySettings();
builder.Services.AddSingleton(claySettings);
Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();

builder.Services.AddClayGridDynamic(builder.Configuration);
builder.Services.AddClayTree(builder.Configuration);
builder.Services.AddScoped<IClayTreeStateStore, ClaySqlTreeStateStore>();
builder.Services.AddScoped<ClayErrorService>();
builder.Services.AddScoped<ISqlErrorHandler>(sp => sp.GetRequiredService<ClayErrorService>());
builder.Services.AddScoped(sp => new DbManager(
    claySettings.ConnectionString,
    sp.GetRequiredService<ISqlErrorHandler>(),
    impersonationIdentityResolver: () => ResolveWindowsIdentityAsync(sp)));
builder.Services.AddScoped<ClayDbReconnectService>();
builder.Services.AddScoped<Clayzor.Lib.Web.DBSelect.Locations.LocationTerritorySelectDataSource>();
builder.Services.AddScoped<Clayzor.Lib.Web.DBSelect.Locations.LocationMoveSelectDataSource>();
builder.Services.AddScoped<ClaySelectAdvancedSearchService>();
var draftSettings = builder.Configuration.BindClayDraftSettings();
builder.Services.AddSingleton(draftSettings);
builder.Services.AddScoped<ClayDraftService>();

builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
builder.Services.AddAuthorization(options => options.FallbackPolicy = options.DefaultPolicy);
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddInventoryThemePreferences(async sp =>
    (await sp.GetRequiredService<AuthenticationStateProvider>().GetAuthenticationStateAsync()).User,
    ClayDensityPreference.Compact);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddMudExtensions(cfg => cfg.WithDefaultDialogOptions(d =>
{
    d.DragMode = MudDialogDragMode.Simple;
    d.Animations = [];
    d.AnimateClose = false;
}));
builder.Services.AddHttpContextAccessor();

var dataProtectionKeysPath = Path.Combine(builder.Environment.ContentRootPath, "DataProtectionKeys");
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath))
    .SetApplicationName("Kesco.App.Web.Locations");

var app = builder.Build();
DbManager.ConfigureWindowsImpersonation(() =>
    app.Services.GetRequiredService<IConfiguration>().GetValue<bool>("Sql:UseWindowsImpersonation")
        ? app.Services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User.Identity as WindowsIdentity
        : null);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}
if (draftSettings.Enabled)
    DraftKeyEndpoint.Map(app);
app.UseStaticFiles();
app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

async Task<WindowsIdentity?> ResolveWindowsIdentityAsync(IServiceProvider services)
{
    if (!services.GetRequiredService<IConfiguration>().GetValue<bool>("Sql:UseWindowsImpersonation"))
        return null;
    if (services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User.Identity
        is WindowsIdentity { IsAuthenticated: true } httpIdentity)
        return httpIdentity;
    var authenticationState = await services.GetRequiredService<AuthenticationStateProvider>().GetAuthenticationStateAsync();
    if (authenticationState.User.Identity is WindowsIdentity { IsAuthenticated: true } circuitIdentity)
        return circuitIdentity;
    throw new InvalidOperationException("Не удалось получить WindowsIdentity текущего пользователя для подключения к SQL Server.");
}
