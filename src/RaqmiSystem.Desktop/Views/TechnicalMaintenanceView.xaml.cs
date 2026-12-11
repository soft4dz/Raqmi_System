using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.TechnicalMaintenance;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.TechnicalMaintenance;

namespace RaqmiSystem.Desktop.Views;

public partial class TechnicalMaintenanceView : UserControl
{
    private ModuleViewContext? context;
    private int generation;
    public TechnicalMaintenanceView() { InitializeComponent(); ResetState(); }
    public void Initialize(ModuleViewContext value)
    {
        context = value; ResetState();
        foreach (var button in new[] { CreateEquipmentButton, ScheduleButton, CreateOrderButton, AssignButton, StartButton, CompleteButton, CancelButton })
            button.IsEnabled = value.HasPermission(PermissionCatalog.TechnicalMaintenanceManage);
    }
    public void ResetState()
    {
        generation++;
        EquipmentGrid.ItemsSource = null; OrdersGrid.ItemsSource = null; Summary.Text = "";
        foreach (var box in new[] { UnitBox, CodeBox, NameBox, LocationBox, IntervalBox, DescriptionBox, TechnicianBox, ResolutionBox }) box.Clear();
        EquipmentDue.SelectedDate = null; OrderDue.SelectedDate = DateTime.Today; PreventiveBox.IsChecked = false;
    }
    public Task LoadAsync() => context is null ? Task.CompletedTask : context.RunAsync(Refresh);
    private async Task Refresh()
    {
        if (context is null) return;
        var token = generation;
        var equipmentId = (EquipmentGrid.SelectedItem as EquipmentResponse)?.Id;
        var orderId = (OrdersGrid.SelectedItem as OrderRow)?.Order.Id;
        var equipment = await context.ApiClient.GetMaintenanceEquipmentAsync(context.ApiBaseUrl, UnitBox.Text.Trim());
        if (token != generation) return;
        var orders = await context.ApiClient.GetMaintenanceOrdersAsync(context.ApiBaseUrl, UnitBox.Text.Trim());
        if (token != generation) return;
        EquipmentGrid.ItemsSource = equipment; OrdersGrid.ItemsSource = orders.Select(x => new OrderRow(x)).ToArray();
        EquipmentGrid.SelectedItem = equipment.FirstOrDefault(x => x.Id == equipmentId);
        OrdersGrid.SelectedItem = OrdersGrid.Items.OfType<OrderRow>().FirstOrDefault(x => x.Order.Id == orderId);
        var due = equipment.Count(x => x.NextMaintenanceDate <= DateOnly.FromDateTime(DateTime.Today));
        Summary.Text = $"{equipment.Count} équipements · {orders.Count(x => x.Status is not WorkOrderStatus.Completed and not WorkOrderStatus.Cancelled)} interventions ouvertes · {due} échéances préventives atteintes";
    }
    private async Task Run(Func<Task> action)
    {
        if (context is null) return;
        await context.RunAsync(async () => { await action(); await Refresh(); });
    }
    private (int?, DateOnly?) Schedule()
    {
        int? days = null;
        if (!string.IsNullOrWhiteSpace(IntervalBox.Text))
        {
            if (!int.TryParse(IntervalBox.Text, out var parsed) || parsed is < 1 or > 3650) throw new InvalidOperationException("La périodicité doit être comprise entre 1 et 3650 jours.");
            days = parsed;
        }
        DateOnly? due = EquipmentDue.SelectedDate is { } date ? DateOnly.FromDateTime(date) : null;
        return (days, due);
    }
    private EquipmentResponse SelectedEquipment() => EquipmentGrid.SelectedItem as EquipmentResponse ?? throw new InvalidOperationException("Sélectionner un équipement dans le premier onglet.");
    private WorkOrderResponse SelectedOrder() => (OrdersGrid.SelectedItem as OrderRow)?.Order ?? throw new InvalidOperationException("Sélectionner une intervention.");
    private async void Refresh_Click(object sender, RoutedEventArgs e) { if (context is not null) await context.RunAsync(Refresh); }
    private async void CreateEquipment_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var (days, due) = Schedule();
        await context!.ApiClient.CreateMaintenanceEquipmentAsync(context.ApiBaseUrl, new(UnitBox.Text, CodeBox.Text, NameBox.Text, LocationBox.Text, days, due));
        CodeBox.Clear(); NameBox.Clear(); LocationBox.Clear();
    });
    private async void Schedule_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var selected = SelectedEquipment(); var (days, due) = Schedule();
        await context!.ApiClient.ScheduleMaintenanceEquipmentAsync(context.ApiBaseUrl, selected.Id, new(days, due));
    });
    private async void CreateOrder_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var selected = SelectedEquipment();
        var date = OrderDue.SelectedDate ?? throw new InvalidOperationException("Indiquer une échéance.");
        await context!.ApiClient.CreateMaintenanceOrderAsync(context.ApiBaseUrl, new(selected.Id, DescriptionBox.Text, (MaintenancePriority)PriorityBox.SelectedIndex, PreventiveBox.IsChecked == true, DateOnly.FromDateTime(date)));
        DescriptionBox.Clear();
    });
    private async void Assign_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var selected = SelectedOrder();
        await context!.ApiClient.AssignMaintenanceOrderAsync(context.ApiBaseUrl, selected.Id, new(TechnicianBox.Text, selected.Version));
    });
    private Task Transition(WorkOrderStatus status) => Run(async () =>
    {
        var selected = SelectedOrder();
        await context!.ApiClient.TransitionMaintenanceOrderAsync(context.ApiBaseUrl, selected.Id, new(status, ResolutionBox.Text, selected.Version));
        ResolutionBox.Clear();
    });
    private async void Start_Click(object sender, RoutedEventArgs e) => await Transition(WorkOrderStatus.InProgress);
    private async void Complete_Click(object sender, RoutedEventArgs e) => await Transition(WorkOrderStatus.Completed);
    private async void Cancel_Click(object sender, RoutedEventArgs e) => await Transition(WorkOrderStatus.Cancelled);
    private sealed record OrderRow(WorkOrderResponse Order)
    {
        public string Description => Order.Description;
        public DateOnly DueDate => Order.DueDate;
        public string? Technician => Order.Technician;
        public bool IsPreventive => Order.IsPreventive;
        public string StatusLabel => Order.Status switch { WorkOrderStatus.Open => "Ouverte", WorkOrderStatus.Assigned => "Affectée", WorkOrderStatus.InProgress => "En cours", WorkOrderStatus.Completed => "Terminée", _ => "Annulée" };
        public string PriorityLabel => Order.Priority switch { MaintenancePriority.Low => "Basse", MaintenancePriority.Urgent => "Urgente", _ => "Normale" };
    }
}
