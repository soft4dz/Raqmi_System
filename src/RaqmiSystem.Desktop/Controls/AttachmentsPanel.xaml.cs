using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Desktop.Views;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Panneau de pieces jointes, pose dans les ecrans metier.
///
/// UN SEUL CONTROLE POUR CINQ ECRANS, et c'est tout l'interet : anomalies, reclamations, contrats
/// fournisseurs, instructions et veille juridique demandaient tous « une piece jointe ». Cinq
/// panneaux copies auraient diverge au premier correctif - et le correctif qui compte ici est
/// celui du paragraphe suivant.
///
/// LE CONTROLE N'OUVRE QUE CE QUE LE SERVEUR AUTORISE. La GED accepte tous les formats, y compris
/// un executable. Ouvrir un fichier revient a le confier aux verbes « open » / « print » du shell
/// Windows, qui EXECUTE un programme. Le serveur, lui, a lu les octets : c'est son verdict qui
/// decide, jamais l'extension - elle est choisie par celui qui depose.
///
/// LE PANNEAU NE SAIT RIEN DU MODULE QUI L'HEBERGE. Deux informations suffisent : le type de
/// l'objet et son identifiant. Aucune colonne n'a ete ajoutee aux cinq modules ; c'est la GED qui
/// porte le lien, et eux n'ont ni migration ni changement de domaine.
/// </summary>
public partial class AttachmentsPanel : UserControl
{
    private ModuleViewContext? context;

    private DocumentSubjectType subjectType;

    private Guid? subjectId;

    private bool busy;

    public AttachmentsPanel()
    {
        InitializeComponent();
        ApplyState();
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyState();
    }

    /// <summary>
    /// Change l'objet suivi et recharge. Appele par l'ecran hote a chaque changement de selection ;
    /// <c>null</c> vide le panneau - une liste qui garderait les pieces de la ligne precedente
    /// ferait croire qu'elles appartiennent a la nouvelle.
    /// </summary>
    public async Task SetSubjectAsync(DocumentSubjectType type, Guid? id)
    {
        subjectType = type;
        subjectId = id;

        if (id is null)
        {
            AttachmentsGrid.ItemsSource = null;
            ApplyState();

            return;
        }

        await ReloadAsync();
    }

    public void ResetState()
    {
        subjectId = null;
        AttachmentsGrid.ItemsSource = null;
        ApplyState();
    }

    private async Task ReloadAsync()
    {
        if (context?.CurrentUserId is null || subjectId is null || busy)
        {
            return;
        }

        busy = true;

        try
        {
            await context.RunAsync(async () =>
            {
                var documents = await context.ApiClient.GetSubjectDocumentsAsync(
                    context.ApiBaseUrl, subjectType, subjectId.Value);

                var selectedId = Selected()?.Id;
                AttachmentsGrid.ItemsSource = documents;
                AttachmentsGrid.SelectedItem = selectedId is null
                    ? null
                    : documents.FirstOrDefault(document => document.Id == selectedId);
            });
        }
        finally
        {
            busy = false;
            ApplyState();
        }
    }

    private StoredDocumentResponse? Selected() => AttachmentsGrid.SelectedItem as StoredDocumentResponse;

    /// <summary>
    /// LES DEUX CLES SONT EXIGEES, comme sur la route. Joindre une piece demande le droit de
    /// deposer ET celui d'ecrire dans le module ou elle se rattache ; n'en verifier qu'une
    /// allumerait un bouton que le serveur refuserait.
    /// </summary>
    private void ApplyState()
    {
        var canRead = context?.HasPermission(PermissionCatalog.DocumentRead) == true;
        var canManage = context?.HasPermission(PermissionCatalog.DocumentManage) == true;
        var canWriteSubject = context?.HasPermission(SubjectPermission(subjectType, write: true)) == true;
        var attached = subjectId is not null;

        IsEnabled = canRead;
        AttachButton.IsEnabled = attached && canManage && canWriteSubject;
        OpenButton.IsEnabled = Selected() is not null;
        ExtractButton.IsEnabled = Selected() is not null && canManage;

        EmptyText.Text = attached
            ? "Aucune pièce jointe"
            : "Sélectionnez une ligne pour voir ses pièces jointes";
    }

    private static string SubjectPermission(DocumentSubjectType type, bool write) => type switch
    {
        DocumentSubjectType.Anomaly => write ? PermissionCatalog.AnomalyManage : PermissionCatalog.AnomalyRead,
        DocumentSubjectType.Complaint => write ? PermissionCatalog.ComplaintManage : PermissionCatalog.ComplaintRead,
        DocumentSubjectType.SupplierContract => write
            ? PermissionCatalog.SupplierContractManage
            : PermissionCatalog.SupplierContractRead,
        DocumentSubjectType.Instruction => write
            ? PermissionCatalog.InstructionManage
            : PermissionCatalog.InstructionRead,
        DocumentSubjectType.RegulatoryText => write
            ? PermissionCatalog.RegulatoryManage
            : PermissionCatalog.RegulatoryRead,
        DocumentSubjectType.Employee => write
            ? PermissionCatalog.HrEmployeeManage
            : PermissionCatalog.HrEmployeeRead,
        DocumentSubjectType.SupplierInvoice => write
            ? PermissionCatalog.SupplierInvoiceManage
            : PermissionCatalog.SupplierInvoiceRead,
        _ => "document.subject.unmapped"
    };

    private void AttachmentSelected(object sender, SelectionChangedEventArgs e) => ApplyState();

    private async void AttachClick(object sender, RoutedEventArgs e)
    {
        if (context is null || subjectId is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Joindre une pièce",
            Filter = "Tous les fichiers|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FileName;

        await context.RunAsync(async () =>
        {
            await context.ApiClient.UploadDocumentAsync(
                context.ApiBaseUrl,
                path,
                Path.GetFileNameWithoutExtension(path),
                // Le classement se precise depuis l'ecran de la GED : ici, le rattachement fait
                // l'essentiel du rangement, et imposer une nature a chaque piece jointe ajouterait
                // un choix a un geste qui doit rester d'un clic.
                DocumentCategory.Autre,
                hotelUnitCode: null,
                tags: null,
                subjectType,
                subjectId,
                retentionUntil: null);
        });

        await ReloadAsync();
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        if (context is null || Selected() is not { } document)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            var downloaded = await context.ApiClient.DownloadDocumentAsync(context.ApiBaseUrl, document.Id);

            new DocumentPreviewWindow(downloaded.Document, downloaded.SafeToOpen)
            {
                Owner = Window.GetWindow(this)
            }.ShowDialog();
        });
    }

    private async void ExtractClick(object sender, RoutedEventArgs e)
    {
        if (context is null || Selected() is not { } document)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            var result = await context.ApiClient.ExtractDocumentTextAsync(context.ApiBaseUrl, document.Id);

            // Le message vient du SERVEUR et dit laquelle des quatre issues s'est produite : un
            // « rien trouve » et un « format non pris en charge » n'appellent pas la meme suite.
            context.SetStatus(result.Message ?? "Analyse terminée.", result.Outcome != TextExtractionOutcome.Extracted);
        });

        await ReloadAsync();
    }
}
