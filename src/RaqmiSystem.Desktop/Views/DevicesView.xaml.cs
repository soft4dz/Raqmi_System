using RaqmiSystem.Application.Integrations;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Integrations;
using System.Windows;
using System.Windows.Controls;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Matériels déclarés (module 13.5). Voir l'en-tête du XAML pour le périmètre — registre,
/// joignabilité, main courante — et pourquoi il est annoncé en tête de l'écran plutôt qu'en note.
/// </summary>
public partial class DevicesView : UserControl
{
    private ModuleViewContext? context;
    private bool canRead;
    private bool canManage;

    private readonly Dictionary<Button, object?> originalToolTips = [];

    private IReadOnlyList<DeviceResponse> devices = [];
    private DeviceDetailResponse? selected;

    public DevicesView()
    {
        InitializeComponent();

        KindComboBox.ItemsSource = Enum.GetValues<DeviceKind>()
            .Select(kind => new EnumOption<DeviceKind>(kind, ModuleEnumLabels.Describe(kind)))
            .ToArray();

        LinkComboBox.ItemsSource = Enum.GetValues<DeviceLink>()
            .Select(link => new EnumOption<DeviceLink>(link, ModuleEnumLabels.Describe(link)))
            .ToArray();
    }

    // ============================== Contrat de vue ==============================

    public void Initialize(ModuleViewContext moduleContext)
    {
        context = moduleContext;
        canRead = moduleContext.HasPermission(PermissionCatalog.DeviceRead);
        canManage = moduleContext.HasPermission(PermissionCatalog.DeviceManage);

        ResetForm();
    }

    public async Task LoadAsync()
    {
        if (context is null || !context.ApiClient.IsAuthenticated)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            if (UnitComboBox.ItemsSource is null)
            {
                var units = await context.ApiClient.GetHotelUnitsAsync(context.ApiBaseUrl, false);

                UnitComboBox.ItemsSource = units
                    .Select(unit => new UnitOption(unit.Code, $"{unit.Code} — {unit.Name}"))
                    .ToArray();

                if (UnitComboBox.Items.Count > 0)
                {
                    UnitComboBox.SelectedIndex = 0;
                }
            }

            await ReloadAsync();
        });
    }

    public void ResetState()
    {
        devices = [];
        selected = null;

        DevicesDataGrid.ItemsSource = null;
        EventsDataGrid.ItemsSource = null;
        UnitComboBox.ItemsSource = null;
        IncludeRetiredCheckBox.IsChecked = false;

        canRead = canManage = false;

        ResetForm();
    }

    // ============================== Chargement ==============================

    private async Task ReloadAsync()
    {
        if (context is null)
        {
            return;
        }

        var previous = selected?.Device.Id;

        devices = [.. await context.ApiClient.GetDevicesAsync(
            context.ApiBaseUrl, null, null, IncludeRetiredCheckBox.IsChecked == true)];

        DevicesDataGrid.ItemsSource = devices.Select(DeviceRow.From).ToArray();

        if (previous is { } id && devices.Any(device => device.Id == id))
        {
            DevicesDataGrid.SelectedItem = DevicesDataGrid.ItemsSource
                .OfType<DeviceRow>()
                .FirstOrDefault(row => row.Id == id);
        }
        else
        {
            ResetForm();
        }
    }

    private async Task SelectAsync(Guid id)
    {
        if (context is null)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.GetDeviceAsync(context.ApiBaseUrl, id);
            ShowSelected();
        });
    }

    // ============================== Formulaire ==============================

    private void ResetForm()
    {
        selected = null;

        CodeTextBox.Text = string.Empty;
        CodeTextBox.IsReadOnly = false;
        LabelTextBox.Text = string.Empty;
        VendorTextBox.Text = string.Empty;
        LocationTextBox.Text = string.Empty;
        EndpointTextBox.Text = string.Empty;
        KindComboBox.SelectedIndex = 0;
        LinkComboBox.SelectedIndex = 0;

        EventsDataGrid.ItemsSource = null;

        FormTitleTextBlock.Text = "Déclarer un matériel";
        SaveDeviceButton.Content = "Déclarer";
        StateHintTextBlock.Text = "Sélectionnez un matériel dans le registre pour le tester ou le corriger.";

        ApplyEndpointHint();
        UpdateActionStates();
    }

    private void ShowSelected()
    {
        if (selected is null)
        {
            ResetForm();
            return;
        }

        var device = selected.Device;

        CodeTextBox.Text = device.Code;
        CodeTextBox.IsReadOnly = true;
        LabelTextBox.Text = device.Label;
        VendorTextBox.Text = device.Vendor ?? string.Empty;
        LocationTextBox.Text = device.Location ?? string.Empty;
        EndpointTextBox.Text = device.Endpoint;
        UnitComboBox.SelectedValue = device.HotelUnitCode;
        KindComboBox.SelectedValue = device.Kind;
        LinkComboBox.SelectedValue = device.Link;

        FormTitleTextBlock.Text = $"{device.Code} — {device.Label}";
        SaveDeviceButton.Content = "Enregistrer";
        StateHintTextBlock.Text = DescribeState(device);

        EventsDataGrid.ItemsSource = selected.Events.Select(EventRow.From).ToArray();

        ApplyEndpointHint();
        UpdateActionStates();
    }

    private static string DescribeState(DeviceResponse device)
    {
        if (device.State is DeviceState.Retire)
        {
            return $"Retiré du service le {device.RetiredAt:dd/MM/yyyy} : {device.RetirementReason}";
        }

        return device.LastProbedAt is { } probed
            ? $"Dernier essai le {probed:dd/MM/yyyy à HH\\hmm} — {device.LastProbeMessage}"
            : "Jamais éprouvé. « Tester » tente une connexion réseau depuis le serveur.";
    }

    /// <summary>
    /// L'aide sous l'adresse SUIT LA LIAISON CHOISIE : la forme attendue n'est pas la même, et le
    /// domaine refuse une adresse réseau sans port. Le dire avant la saisie évite un refus après.
    /// </summary>
    private void ApplyEndpointHint()
    {
        var link = LinkComboBox.SelectedValue as DeviceLink? ?? DeviceLink.Reseau;

        EndpointHintTextBlock.Text = link switch
        {
            DeviceLink.Reseau => "Forme « hôte:port », par exemple 192.168.1.40:4370. Seuls ces matériels sont éprouvables depuis le serveur.",
            DeviceLink.Serie => "Port série du poste, par exemple COM3. Non éprouvable depuis le serveur.",
            _ => "Nom du périphérique USB sur le poste. Non éprouvable depuis le serveur."
        };
    }

    // ============================== Actions ==============================

    private void LinkComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyEndpointHint();
        UpdateActionStates();
    }

    private async void RefreshDevicesButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is not null)
        {
            await context.RunAsync(ReloadAsync);
        }
    }

    private async void IncludeRetiredCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (context is not null)
        {
            await context.RunAsync(ReloadAsync);
        }
    }

    private void NewDeviceButton_Click(object sender, RoutedEventArgs e)
    {
        DevicesDataGrid.SelectedItem = null;
        ResetForm();
    }

    private async void DevicesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DevicesDataGrid.SelectedItem is DeviceRow row)
        {
            await SelectAsync(row.Id);
        }
    }

    private async void SaveDeviceButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        var label = LabelTextBox.Text.Trim();
        var endpoint = EndpointTextBox.Text.Trim();

        if (label.Length == 0 || endpoint.Length == 0)
        {
            context.SetStatus("Le libellé et l'adresse du matériel sont obligatoires.", true);
            return;
        }

        var link = (DeviceLink)LinkComboBox.SelectedValue!;
        var vendor = Nullify(VendorTextBox.Text);
        var location = Nullify(LocationTextBox.Text);

        if (selected is { } current)
        {
            await context.RunAsync(async () =>
            {
                selected = await context.ApiClient.AmendDeviceAsync(
                    context.ApiBaseUrl,
                    current.Device.Id,
                    new AmendDeviceRequest(label, vendor, location, link, endpoint));

                await ReloadAsync();
                ShowSelected();
                context.SetStatus($"Matériel « {current.Device.Code} » enregistré.", false);
            });

            return;
        }

        var code = CodeTextBox.Text.Trim();

        if (code.Length == 0 || UnitComboBox.SelectedValue is not string unit)
        {
            context.SetStatus("Le code du matériel et son unité hôtelière sont obligatoires.", true);
            return;
        }

        await context.RunAsync(async () =>
        {
            var declared = await context.ApiClient.DeclareDeviceAsync(
                context.ApiBaseUrl,
                new DeclareDeviceRequest(
                    code, unit, (DeviceKind)KindComboBox.SelectedValue!, label, vendor, location, link, endpoint));

            await ReloadAsync();
            await SelectAsync(declared.Device.Id);
            context.SetStatus($"Matériel « {declared.Device.Code} » déclaré.", false);
        });
    }

    private async void ProbeButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.ProbeDeviceAsync(context.ApiBaseUrl, current.Device.Id);

            await ReloadAsync();
            ShowSelected();

            // Le message d'etat REPREND le resultat de l'essai : c'est ce que l'exploitant
            // recopiera au technicien, et le chercher dans la grille lui ferait perdre du temps.
            context.SetStatus(
                selected.Device.LastProbeMessage ?? "Essai effectué.",
                selected.Device.State is DeviceState.Injoignable);
        });
    }

    private async void ObserveButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        var message = AskForText(
            "Observation",
            $"Que consigner dans la main courante de « {current.Device.Code} » ?");

        if (message is null)
        {
            return;
        }

        // Une observation qui commence par « ok » ou « rien a signaler » est un constat favorable ;
        // tout le reste est traite comme un incident et colore la pastille en rouge. Le critere est
        // grossier ET ASSUME : demander en plus a l'exploitant de qualifier son observation le
        // ferait renoncer a la saisir.
        var favourable = message.StartsWith("ok", StringComparison.OrdinalIgnoreCase)
            || message.StartsWith("rien à signaler", StringComparison.OrdinalIgnoreCase)
            || message.StartsWith("rien a signaler", StringComparison.OrdinalIgnoreCase);

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.RecordDeviceObservationAsync(
                context.ApiBaseUrl, current.Device.Id, new RecordDeviceObservationRequest(message, favourable));

            ShowSelected();
            context.SetStatus("Observation consignée.", false);
        });
    }

    private async void RetireButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        var reason = AskForText(
            "Retirer du service",
            $"Pourquoi « {current.Device.Code} — {current.Device.Label} » est-il retiré du service ?");

        if (reason is null)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.RetireDeviceAsync(
                context.ApiBaseUrl, current.Device.Id, new RetireDeviceRequest(reason));

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Matériel « {current.Device.Code} » retiré du service.", false);
        });
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.RestoreDeviceAsync(context.ApiBaseUrl, current.Device.Id);

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Matériel « {current.Device.Code} » remis en service.", false);
        });
    }

    // ============================== États des actions ==============================

    private void UpdateActionStates()
    {
        var device = selected?.Device;
        var active = device is not null && device.State is not DeviceState.Retire;

        var manageReason = canManage ? null : "Permission « integration.device.manage » requise.";
        var noSelection = device is null ? "Sélectionnez un matériel dans le registre." : null;
        var retired = device?.State is DeviceState.Retire ? "Ce matériel est retiré du service." : null;

        SetActionState(SaveDeviceButton, canManage && (device is null || active), manageReason ?? retired);

        SetActionState(ProbeButton,
            canManage && active && device?.Link is DeviceLink.Reseau,
            manageReason ?? noSelection ?? retired
                ?? "Un matériel série ou USB est branché sur le poste : le serveur ne peut pas l'atteindre.");

        SetActionState(ObserveButton, canManage && active, manageReason ?? noSelection ?? retired);
        SetActionState(RetireButton, canManage && active, manageReason ?? noSelection ?? retired);

        SetActionState(RestoreButton,
            canManage && device?.State is DeviceState.Retire,
            manageReason ?? noSelection ?? "Ce matériel est déjà en service.");

        NewDeviceButton.IsEnabled = canManage;
        RefreshDevicesButton.IsEnabled = canRead;
    }

    private void SetActionState(Button button, bool enabled, string? reason)
    {
        if (!originalToolTips.ContainsKey(button))
        {
            originalToolTips[button] = button.ToolTip;
        }

        button.IsEnabled = enabled;
        button.ToolTip = reason ?? originalToolTips[button];
    }

    // ============================== Outils ==============================

    private string? AskForText(string caption, string message)
    {
        var prompt = new PmsPromptWindow(message, caption, string.Empty)
        {
            Owner = Window.GetWindow(this)
        };

        return prompt.ShowDialog() == true && !string.IsNullOrWhiteSpace(prompt.Answer)
            ? prompt.Answer.Trim()
            : null;
    }

    private static string? Nullify(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    // ============================== Modèles d'affichage ==============================

    private sealed record UnitOption(string Code, string Label);

    private sealed record EnumOption<T>(T Value, string Label) where T : struct, Enum;

    private sealed record DeviceRow(
        Guid Id, string HotelUnitCode, string Code, string KindLabel, string Label,
        string? Location, string Endpoint, string StateLabel, string LastProbeText)
    {
        public static DeviceRow From(DeviceResponse device) => new(
            device.Id,
            device.HotelUnitCode,
            device.Code,
            ModuleEnumLabels.Describe(device.Kind),
            device.Label,
            device.Location,
            device.Endpoint,
            ModuleEnumLabels.Describe(device.State),
            device.LastProbedAt is { } probed ? $"{probed:dd/MM HH\\hmm} — {device.LastProbeMessage}" : "—");
    }

    private sealed record EventRow(string OccurredText, string KindLabel, bool Success, string Message, string RecordedBy)
    {
        public static EventRow From(DeviceEventResponse entry) => new(
            entry.OccurredAt.ToLocalTime().ToString("dd/MM/yyyy HH\\hmm"),
            ModuleEnumLabels.Describe(entry.Kind),
            entry.Success,
            entry.Message,
            entry.RecordedBy);
    }
}
