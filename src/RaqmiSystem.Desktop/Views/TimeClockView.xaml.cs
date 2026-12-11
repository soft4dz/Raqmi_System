using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RaqmiSystem.Application.TimeClock;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.TimeClock;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Pointeuses et badgeuses (module 21.2). Trois onglets : badgeuses, imports, pointages.
///
/// L'IMPORT LIT UN FICHIER, IL NE PARLE PAS AU BOITIER. Aucune badgeuse du marche n'est
/// interrogee directement : l'exploitant exporte son fichier depuis le logiciel du constructeur et
/// le depose ici. C'est ecrit a l'ecran plutot que devine.
///
/// LA LECTURE EST DELIBEREMENT TOLERANTE SUR LA FORME ET STRICTE SUR LE FOND. Separateur
/// point-virgule ou tabulation, en-tete optionnel, sens ecrit en francais, en anglais ou en une
/// lettre : les exports de badgeuses ne se ressemblent pas. Mais une ligne dont l'instant ou le
/// sens ne se lit pas est REFUSEE et NOMMEE, jamais devinee - une heure inventee se retrouverait
/// dans un decompte de temps de travail.
///
/// RIEN N'EST ENVOYE AVANT QUE LE FICHIER ENTIER SOIT LU : un import a moitie applique laisserait
/// une journee tronquee qu'aucun ecran ne signalerait.
/// </summary>
public partial class TimeClockView : UserControl
{
    /// <summary>Formes acceptees pour le sens du passage, quelle que soit la casse.</summary>
    private static readonly Dictionary<string, ClockingDirection> Directions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["E"] = ClockingDirection.In,
            ["IN"] = ClockingDirection.In,
            ["ENTREE"] = ClockingDirection.In,
            ["ENTRÉE"] = ClockingDirection.In,
            ["S"] = ClockingDirection.Out,
            ["OUT"] = ClockingDirection.Out,
            ["SORTIE"] = ClockingDirection.Out
        };

    // 0 ET 1 NE SONT VOLONTAIREMENT PAS ACCEPTES. Les constructeurs ne s'accordent pas sur leur
    // sens : chez les uns 0 est une entree, chez les autres une sortie. Les admettre reviendrait a
    // deviner, et une entree lue comme une sortie inverse une journee de travail entiere sans que
    // rien ne le signale. Un fichier code en 0/1 doit etre converti avant depot.

    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public TimeClockView()
    {
        InitializeComponent();
        RecordDatePicker.SelectedDate = DateTime.Today;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        DevicesGrid.ItemsSource = null;
        ImportsGrid.ItemsSource = null;
        RecordsGrid.ItemsSource = null;
        ImportDeviceBox.ItemsSource = null;
        RecordDeviceBox.ItemsSource = null;
        ImportResultPanel.Visibility = Visibility.Collapsed;
        ReconcileSummaryText.Text = string.Empty;
        ClearDeviceForm();
    }

    public Task LoadAsync() => Run(LoadInnerAsync);

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        IsEnabled = false;

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
            ApplyPermissions();
        }
    }

    /// <summary>Confort d'interface : le serveur refuse de toute facon.</summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.ClockingManage) == true;

        DeviceFormPanel.IsEnabled = manage;
        ImportPanel.IsEnabled = manage;
        ReconcileButton.IsEnabled = manage;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// « Inclure les badgeuses desactivees » change la REQUETE, pas seulement l'affichage : le
    /// serveur filtre. La cocher recharge donc.
    /// </summary>
    private async void ShowInactiveClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void CreateDeviceClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await context!.ApiClient.CreateTimeClockDeviceAsync(
            context.ApiBaseUrl,
            new CreateTimeClockDeviceRequest(
                DeviceUnitBox.Text, DeviceCodeBox.Text, DeviceLabelBox.Text, NullIfBlank(DeviceLocationBox.Text)));

        ClearDeviceForm();
        await LoadInnerAsync();
    });

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (ImportDeviceBox.SelectedItem is not TimeClockDeviceResponse device)
        {
            context?.SetStatus("Sélectionnez la badgeuse dont provient le fichier.", true);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Fichier de pointages",
            Filter = "Fichiers de pointages (*.csv;*.txt)|*.csv;*.txt|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        // LECTURE COMPLETE AVANT TOUT ENVOI : si une seule ligne ne se lit pas, rien n'est importe
        // et le numero de ligne fautive est donne. Un import a moitie applique laisserait une
        // journee tronquee que personne ne verrait.
        List<ClockingLine> lines;

        try
        {
            lines = ReadClockingFile(dialog.FileName, out var rejectedLine);

            if (rejectedLine is not null)
            {
                context?.SetStatus($"Import annulé : {rejectedLine}", true);
                return;
            }
        }
        catch (IOException exception)
        {
            context?.SetStatus($"Fichier illisible : {exception.Message}", true);
            return;
        }
        catch (UnauthorizedAccessException exception)
        {
            context?.SetStatus($"Fichier illisible : {exception.Message}", true);
            return;
        }

        if (lines.Count == 0)
        {
            context?.SetStatus("Le fichier ne contient aucune ligne de pointage.", true);
            return;
        }

        await Run(async () =>
        {
            var summary = await context!.ApiClient.ImportClockingsAsync(
                context.ApiBaseUrl,
                new ImportClockingsRequest(device.Code, Path.GetFileName(dialog.FileName), lines));

            ImportFileText.Text = summary.Source;
            ImportTotalText.Text = summary.TotalRows.ToString(CultureInfo.CurrentCulture);
            ImportMatchedText.Text = summary.MatchedRows.ToString(CultureInfo.CurrentCulture);
            ImportRejectedText.Text = summary.RejectedRows.ToString(CultureInfo.CurrentCulture);
            ImportDuplicateText.Text = summary.DuplicateRows.ToString(CultureInfo.CurrentCulture);

            // Le rouge n'apparait que s'il y a REELLEMENT des lignes non rattachees : un « 0 »
            // en rouge banalise la couleur et la rend invisible le jour ou elle compte.
            ImportRejectedText.SetResourceReference(
                StyleProperty, summary.RejectedRows > 0 ? "MetricValueAlertText" : "MetricValueText");

            ImportResultPanel.Visibility = Visibility.Visible;

            await LoadInnerAsync();
        });
    }

    private async void ReconcileClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (RecordDatePicker.SelectedDate is not DateTime day)
        {
            context!.SetStatus("Choisissez la journée à rapprocher.", true);
            return;
        }

        var matched = await context!.ApiClient.ReconcileClockingsAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(day));

        ReconcileSummaryText.Text = matched == 0
            ? "Aucun pointage supplémentaire n'a pu être rattaché."
            : $"{matched} pointage(s) rattaché(s).";

        await LoadRecordsAsync();
    });

    // Trois noms distincts plutot qu'un seul surcharge : le DatePicker, la liste deroulante et la
    // case a cocher exposent des delegues differents, et laisser le compilateur choisir entre des
    // surcharges dont l'une accepte la classe de base est une ambiguite qu'on evite en nommant.
    private async void RecordDateChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadRecordsAsync);

    private async void RecordDeviceChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadRecordsAsync);

    private async void OnlyRejectedClick(object sender, RoutedEventArgs e) => await Run(LoadRecordsAsync);

    private async void ClearRecordDeviceClick(object sender, RoutedEventArgs e)
    {
        RecordDeviceBox.SelectedItem = null;
        await Run(LoadRecordsAsync);
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var devices = await context!.ApiClient.GetTimeClockDevicesAsync(
            context.ApiBaseUrl, ShowInactiveBox.IsChecked == true);
        var imports = await context.ApiClient.GetClockingImportsAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        DevicesGrid.ItemsSource = devices;
        ImportsGrid.ItemsSource = imports;

        // Seules les badgeuses ACTIVES recoivent un import : le serveur refuse les autres.
        var active = devices.Where(device => device.IsActive).ToList();
        var importSelection = (ImportDeviceBox.SelectedItem as TimeClockDeviceResponse)?.Code;
        var recordSelection = (RecordDeviceBox.SelectedItem as TimeClockDeviceResponse)?.Code;

        ImportDeviceBox.ItemsSource = active;
        RecordDeviceBox.ItemsSource = devices;
        ImportDeviceBox.SelectedItem = active.FirstOrDefault(device => device.Code == importSelection);
        RecordDeviceBox.SelectedItem = devices.FirstOrDefault(device => device.Code == recordSelection);

        MetricDevicesText.Text = active.Count.ToString(CultureInfo.CurrentCulture);

        // « Muettes » ne compte QUE les badgeuses actives : une badgeuse desactivee est muette par
        // construction, la signaler serait une fausse alerte permanente.
        var silent = active.Count(device => device.IsSilent);
        MetricSilentText.Text = silent.ToString(CultureInfo.CurrentCulture);
        MetricSilentText.SetResourceReference(
            StyleProperty, silent > 0 ? "MetricValueAlertText" : "MetricValueText");

        await LoadRecordsAsync();
    }

    private async Task LoadRecordsAsync()
    {
        if (context is null || RecordDatePicker.SelectedDate is not DateTime day)
        {
            return;
        }

        var token = generation;
        var records = await context.ApiClient.GetClockingRecordsAsync(
            context.ApiBaseUrl,
            DateOnly.FromDateTime(day),
            (RecordDeviceBox.SelectedItem as TimeClockDeviceResponse)?.Code,
            OnlyRejectedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        RecordsGrid.ItemsSource = records;

        // Les deux nombres de la journee suivent le FILTRE affiche : ils comptent ce que la
        // grille montre, pas une autre population. Un bandeau qui compterait autre chose que la
        // liste sous les yeux serait un troisieme chiffre a rapprocher.
        var unmatched = records.Count(record => !record.IsMatched);

        MetricRecordsText.Text = records.Count.ToString(CultureInfo.CurrentCulture);
        MetricUnmatchedText.Text = unmatched.ToString(CultureInfo.CurrentCulture);
        MetricUnmatchedText.SetResourceReference(
            StyleProperty, unmatched > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    /// <summary>
    /// Lit le fichier de badgeuse. Rend les lignes lues ; <paramref name="rejected"/> nomme la
    /// premiere ligne illisible, auquel cas RIEN ne doit etre importe.
    /// </summary>
    private static List<ClockingLine> ReadClockingFile(string path, out string? rejected)
    {
        var lines = new List<ClockingLine>();
        rejected = null;

        var number = 0;

        foreach (var raw in File.ReadLines(path))
        {
            number++;

            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var cells = raw.Split([';', '\t'], StringSplitOptions.TrimEntries);

            if (cells.Length < 3)
            {
                // Un en-tete est tolere en PREMIERE ligne seulement : plus loin, une ligne courte
                // est une donnee perdue, pas une commodite de mise en forme.
                if (number == 1)
                {
                    continue;
                }

                rejected = $"ligne {number} — trois colonnes attendues (badge ; instant ; sens).";
                return lines;
            }

            if (!DateTimeOffset.TryParse(
                    cells[1], CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var stampedAt)
                && !DateTimeOffset.TryParse(
                    cells[1], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out stampedAt))
            {
                if (number == 1)
                {
                    continue;
                }

                rejected = $"ligne {number} — l'instant « {cells[1]} » ne se lit pas.";
                return lines;
            }

            if (!Directions.TryGetValue(cells[2], out var direction))
            {
                rejected = $"ligne {number} — le sens « {cells[2]} » est inconnu (E/S, Entrée/Sortie, In/Out).";
                return lines;
            }

            if (string.IsNullOrWhiteSpace(cells[0]))
            {
                rejected = $"ligne {number} — le numéro de badge est vide.";
                return lines;
            }

            lines.Add(new ClockingLine(cells[0], stampedAt, direction));
        }

        return lines;
    }

    private void ClearDeviceForm()
    {
        DeviceUnitBox.Clear();
        DeviceCodeBox.Clear();
        DeviceLabelBox.Clear();
        DeviceLocationBox.Clear();
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
