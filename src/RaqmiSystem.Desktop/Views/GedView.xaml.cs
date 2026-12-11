using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Gestion documentaire (module 27).
///
/// L'ECRAN REPREND LES REGLES DU SERVEUR AU LIEU DE LES CONTOURNER. Une piece scellee n'offre plus
/// ni « verser une version » ni « retirer » - c'est exactement ce que le scellement empeche, et
/// laisser les boutons allumes ferait croire le contraire. Une piece retirée n'offre que
/// « rétablir ».
///
/// « SCELLER » N'EST PAS « SIGNER », et le mot signature n'apparait nulle part dans cet ecran : le
/// produit n'a ni certificat qualifie, ni autorite de certification, ni horodatage qualifie.
/// Afficher « signé » sur une piece qui ne l'est pas au sens legal serait exactement le genre de
/// garantie qu'on decouvre fausse devant un controle.
/// </summary>
public partial class GedView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public GedView()
    {
        InitializeComponent();

        CategoryBox.ItemsSource = EnumOption<DocumentCategory>.All;
        CategoryFilterBox.ItemsSource = CategoryFilter.All;
        CategoryBox.SelectedIndex = 0;
        CategoryFilterBox.SelectedIndex = 0;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        DocumentsGrid.ItemsSource = null;
        SearchBox.Clear();
        TitleBox.Clear();
        TagsBox.Clear();
        UnitBox.Clear();
        WithdrawalBox.Clear();
        CategoryBox.SelectedIndex = 0;
        CategoryFilterBox.SelectedIndex = 0;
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

    /// <summary>
    /// Confort d'interface : le serveur refuse de toute facon. L'etat de la ligne selectionnee
    /// eteint en plus ce qu'il refuserait - un bouton allume qui repond 400 est une promesse
    /// rompue.
    /// </summary>
    private void ApplyPermissions()
    {
        var canManage = context?.HasPermission(PermissionCatalog.DocumentManage) == true;
        var canSeal = context?.HasPermission(PermissionCatalog.DocumentSeal) == true;
        var selected = Selected();

        var live = selected is { Status: DocumentStatus.Active };
        var sealed_ = selected?.IsSealed == true;

        UploadButton.IsEnabled = canManage;
        OpenButton.IsEnabled = selected is { CurrentVersionNumber: > 0 };

        // Une pièce scellée ne reçoit plus de version et ne se retire plus : c'est la définition
        // du gel légal, pas une restriction de confort.
        NewVersionButton.IsEnabled = canManage && live && !sealed_;
        WithdrawButton.IsEnabled = canManage && live && !sealed_;
        WithdrawalBox.IsEnabled = canManage && live && !sealed_;
        CheckOutButton.IsEnabled = canManage && live && !sealed_;
        ExtractButton.IsEnabled = canManage && selected is { CurrentVersionNumber: > 0 };
        SealButton.IsEnabled = canSeal && live && !sealed_ && selected is { CurrentVersionNumber: > 0 };
        RestoreButton.IsEnabled = canManage && selected is { Status: DocumentStatus.Withdrawn };

        CheckOutButton.Content = selected?.CheckedOutBy is null ? "Réserver" : "Rendre";
    }

    private StoredDocumentResponse? Selected() =>
        (DocumentsGrid.SelectedItem as DocumentSearchHit)?.Document;

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void FilterClicked(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void FilterChanged(object sender, SelectionChangedEventArgs e) => await LoadAsync();

    private async void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await LoadAsync();
        }
    }

    private void DocumentSelected(object sender, SelectionChangedEventArgs e)
    {
        var document = Selected();

        SelectionHeaderText.Text = document is null
            ? "PIÈCE SÉLECTIONNÉE"
            : $"{document.Reference} — {document.Title.ToUpperInvariant()}";

        DetailText.Text = Describe(document);
        ApplyPermissions();
    }

    /// <summary>
    /// Ce que la pièce raconte d'elle-même. Le scellement s'y lit AVEC son empreinte : c'est la
    /// seule chose qui donne un sens au geste — sans elle, « scellée » n'est qu'une étiquette.
    /// </summary>
    private static string Describe(StoredDocumentResponse? document)
    {
        if (document is null)
        {
            return "Sélectionnez une pièce pour voir son historique.";
        }

        var parts = new List<string>
        {
            $"Version {document.CurrentVersionNumber}",
            $"déposée le {document.DepositedAt.ToLocalTime():dd/MM/yyyy à HH:mm} par {document.CreatedByActor}"
        };

        if (document.SizeBytes is { } size)
        {
            parts.Add($"{size / 1024.0:N0} Ko");
        }

        if (document.ContentTypeMismatch)
        {
            parts.Add("ATTENTION : le fichier n'est pas du type que son nom annonce");
        }

        if (document.IsSealed)
        {
            parts.Add($"scellée le {document.SealedAt?.ToLocalTime():dd/MM/yyyy} par {document.SealedBy} "
                + $"sur la version {document.SealedVersionNumber} (empreinte {document.SealedSha256?[..12]}…)");
        }

        if (document.CheckedOutBy is { } holder)
        {
            parts.Add($"réservée par {holder}");
        }

        if (document.WithdrawalReason is { } reason)
        {
            parts.Add($"retirée le {document.WithdrawnAt?.ToLocalTime():dd/MM/yyyy} par {document.WithdrawnBy} : {reason}");
        }

        if (document.RetentionUntil is { } until)
        {
            parts.Add($"à conserver jusqu'au {until:dd/MM/yyyy} (aucune purge automatique)");
        }

        return string.Join(" · ", parts);
    }

    private async void UploadClick(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        if (CategoryBox.SelectedItem is not EnumOption<DocumentCategory> category)
        {
            context.SetStatus("Choisissez la nature de la pièce.", true);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Déposer une pièce",
            Filter = "Tous les fichiers|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FileName;
        var title = string.IsNullOrWhiteSpace(TitleBox.Text)
            ? Path.GetFileNameWithoutExtension(path)
            : TitleBox.Text;

        await Run(async () =>
        {
            await context.ApiClient.UploadDocumentAsync(
                context.ApiBaseUrl,
                path,
                title,
                category.Value,
                NullIfBlank(UnitBox.Text),
                NullIfBlank(TagsBox.Text),
                subjectType: null,
                subjectId: null,
                retentionUntil: null);

            TitleBox.Clear();
            TagsBox.Clear();
            await LoadInnerAsync();
        });
    }

    private async void NewVersionClick(object sender, RoutedEventArgs e)
    {
        if (context is null || Selected() is not { } document)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"Verser une version de {document.Reference}",
            Filter = "Tous les fichiers|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FileName;

        await Run(async () =>
        {
            await context.ApiClient.AddDocumentVersionAsync(context.ApiBaseUrl, document.Id, path, null);
            await LoadInnerAsync();
        });
    }

    private async void OpenClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        var downloaded = await context!.ApiClient.DownloadDocumentAsync(context.ApiBaseUrl, document.Id);

        new DocumentPreviewWindow(downloaded.Document, downloaded.SafeToOpen)
        {
            Owner = Window.GetWindow(this)
        }.ShowDialog();
    });

    private async void ExtractClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        var result = await context!.ApiClient.ExtractDocumentTextAsync(context.ApiBaseUrl, document.Id);

        context.SetStatus(
            result.Message ?? "Analyse terminée.",
            result.Outcome != TextExtractionOutcome.Extracted);

        await LoadInnerAsync();
    });

    private async void CheckOutClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        if (document.CheckedOutBy is null)
        {
            await context!.ApiClient.CheckOutDocumentAsync(context.ApiBaseUrl, document.Id);
        }
        else
        {
            // Force reste a false : reprendre la piece de quelqu'un d'autre a sa propre cle, et
            // l'ecran ne le propose pas - c'est un geste de responsable, pas un bouton qu'on
            // clique par reflexe.
            await context!.ApiClient.CheckInDocumentAsync(context.ApiBaseUrl, document.Id, force: false);
        }

        await LoadInnerAsync();
    });

    private async void SealClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        await context!.ApiClient.SealDocumentAsync(context.ApiBaseUrl, document.Id);
        await LoadInnerAsync();
    });

    private async void WithdrawClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(WithdrawalBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire : une pièce retirée reste lisible avec sa raison.", true);
            return;
        }

        await context!.ApiClient.WithdrawDocumentAsync(context.ApiBaseUrl, document.Id, WithdrawalBox.Text);
        WithdrawalBox.Clear();
        await LoadInnerAsync();
    });

    private async void RestoreClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected() is not { } document)
        {
            return;
        }

        await context!.ApiClient.RestoreDocumentAsync(context.ApiBaseUrl, document.Id);
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var filter = CategoryFilterBox.SelectedItem as CategoryFilter;

        var hits = await context!.ApiClient.SearchDocumentsAsync(
            context.ApiBaseUrl,
            SearchBox.Text,
            filter?.Value,
            IncludeWithdrawnBox.IsChecked == true,
            OnlySealedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        var selectedId = Selected()?.Id;
        DocumentsGrid.ItemsSource = hits;
        DocumentsGrid.SelectedItem = selectedId is null
            ? null
            : hits.FirstOrDefault(hit => hit.Document.Id == selectedId);

        // Le bandeau compte ce que la grille montre, jamais une autre population.
        MetricFoundText.Text = hits.Count.ToString(CultureInfo.CurrentCulture);
        MetricSearchableText.Text = hits
            .Count(hit => hit.Document.Extraction == TextExtractionOutcome.Extracted)
            .ToString(CultureInfo.CurrentCulture);
        MetricSealedText.Text = hits.Count(hit => hit.Document.IsSealed).ToString(CultureInfo.CurrentCulture);

        var mismatched = hits.Count(hit => hit.Document.ContentTypeMismatch);
        MetricMismatchText.Text = mismatched.ToString(CultureInfo.CurrentCulture);

        // UN FICHIER QUI N'EST PAS CE QU'IL ANNONCE EST LE SEUL CHIFFRE QUI PASSE EN ROUGE :
        // peindre aussi « scellées » banaliserait celui-là.
        MetricMismatchText.SetResourceReference(
            StyleProperty, mismatched > 0 ? "MetricValueAlertText" : "MetricValueText");

        DetailText.Text = Describe(Selected());
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Option du filtre de nature. <see cref="EnumOption{TEnum}"/> ne peut pas porter « Toutes les
    /// natures » : il enumere les valeurs declarees, et l'absence de filtre n'en est pas une.
    /// </summary>
    private sealed record CategoryFilter(DocumentCategory? Value, string Label)
    {
        public static IReadOnlyList<CategoryFilter> All { get; } =
            new[] { new CategoryFilter(null, "Toutes les natures") }
                .Concat(EnumOption<DocumentCategory>.All
                    .Select(option => new CategoryFilter(option.Value, option.Label)))
                .ToList();
    }
}
