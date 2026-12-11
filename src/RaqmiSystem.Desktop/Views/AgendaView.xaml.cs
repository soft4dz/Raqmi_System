using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Workspace;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Mon agenda (module 1.11, domaine 01 Mon espace) : vues jour, semaine et mois, liste des
/// quatorze prochains jours, et saisie des événements personnels.
///
/// LE SERVEUR DÉCIDE DE CE QUI S'AFFICHE. Il ne rend que les événements du compte et les
/// échéances des modules qu'il peut lire, dans ses unités ; l'écran n'ajoute aucun filtre et ne
/// devine aucun droit. Il ne fait que ranger par jour et colorer par source.
///
/// UNE SEULE LECTURE PAR AFFICHAGE quand c'est possible : la période affichée et les quatorze
/// prochains jours sont demandés ensemble si leur union tient dans les 93 jours permis, en deux
/// appels sinon (un mois lointain).
///
/// Les heures sont celles d'Alger, comme partout dans le produit (<see cref="BusinessClock"/>).
/// </summary>
public partial class AgendaView : UserControl
{
    private const int UpcomingDays = 14;

    private const int MonthCellMaxChips = 3;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private static readonly IReadOnlyList<ReminderChoice> StandardReminders =
    [
        new(null, "Aucun rappel"),
        new(0, "À l'heure de l'événement"),
        new(15, "15 minutes avant"),
        new(30, "30 minutes avant"),
        new(60, "1 heure avant"),
        new(120, "2 heures avant"),
        new(24 * 60, "La veille (24 heures avant)"),
        new(2 * 24 * 60, "2 jours avant"),
        new(7 * 24 * 60, "1 semaine avant")
    ];

    private ModuleViewContext? context;

    private Action? remindersChanged;

    private AgendaMode mode = AgendaMode.Month;

    private DateOnly anchor = BusinessClock.Today();

    private DateOnly today = BusinessClock.Today();

    private List<AgendaItem> items = [];

    private IReadOnlyList<AgendaSourceKind> visibleSources = [];

    private Guid? editingId;

    private int generation;

    private bool busy;

    public AgendaView()
    {
        InitializeComponent();
        ReminderComboBox.ItemsSource = StandardReminders;
        ResetForm(anchor);
    }

    public void Initialize(ModuleViewContext value, Action onRemindersChanged)
    {
        context = value;
        remindersChanged = onRemindersChanged;
    }

    public void ResetState()
    {
        generation++;
        items = [];
        visibleSources = [];
        today = BusinessClock.Today();
        anchor = today;
        mode = AgendaMode.Month;
        MonthModeRadio.IsChecked = true;
        CalendarGrid.Children.Clear();
        CalendarGrid.RowDefinitions.Clear();
        CalendarGrid.ColumnDefinitions.Clear();
        LegendPanel.Children.Clear();
        UpcomingPanel.Children.Clear();
        UpcomingEmptyText.Visibility = Visibility.Collapsed;
        CountText.Text = string.Empty;
        PeriodText.Text = string.Empty;
        ResetForm(today);
    }

    public Task LoadAsync() => Run(ReloadAsync);

    // ------------------------------------------------------------------ lecture

    private async Task ReloadAsync()
    {
        var current = context!;
        var token = generation;

        var (from, to) = DisplayedRange();
        var upcomingFrom = today;
        var upcomingTo = today.AddDays(UpcomingDays - 1);

        var loadFrom = from < upcomingFrom ? from : upcomingFrom;
        var loadTo = to > upcomingTo ? to : upcomingTo;

        var responses = new List<AgendaResponse>();

        if (loadTo.DayNumber - loadFrom.DayNumber + 1 <= AgendaLimits.MaxRangeDays)
        {
            responses.Add(await current.ApiClient.GetAgendaAsync(current.ApiBaseUrl, loadFrom, loadTo));
        }
        else
        {
            responses.Add(await current.ApiClient.GetAgendaAsync(current.ApiBaseUrl, from, to));
            responses.Add(await current.ApiClient.GetAgendaAsync(current.ApiBaseUrl, upcomingFrom, upcomingTo));
        }

        if (token != generation)
        {
            return;
        }

        // La date du jour est celle du SERVEUR : un poste à l'heure fausse ne décale pas la liste
        // des quatorze prochains jours.
        var serverToday = responses[0].Today;

        if (serverToday != today)
        {
            today = serverToday;
        }

        visibleSources = responses[0].VisibleSources;
        items = Merge(responses);
        Render();
    }

    private static List<AgendaItem> Merge(IEnumerable<AgendaResponse> responses)
    {
        var merged = new Dictionary<(AgendaSourceKind, Guid), AgendaItem>();

        foreach (var response in responses)
        {
            foreach (var calendarEvent in response.Events)
            {
                merged[(AgendaSourceKind.Personal, calendarEvent.Id)] = AgendaItem.From(calendarEvent);
            }

            foreach (var deadline in response.Deadlines)
            {
                merged[(deadline.Source, deadline.SourceId)] = AgendaItem.From(deadline);
            }
        }

        return merged.Values.ToList();
    }

    // ------------------------------------------------------------------ période

    private (DateOnly From, DateOnly To) DisplayedRange()
    {
        switch (mode)
        {
            case AgendaMode.Day:
                return (anchor, anchor);

            case AgendaMode.Week:
                var monday = MondayOf(anchor);
                return (monday, monday.AddDays(6));

            default:
                var first = new DateOnly(anchor.Year, anchor.Month, 1);
                var start = MondayOf(first);
                return (start, start.AddDays(41));
        }
    }

    private static DateOnly MondayOf(DateOnly day)
    {
        // DayOfWeek : dimanche = 0. La semaine commence le lundi, comme le calendrier algérien
        // administratif.
        var offset = ((int)day.DayOfWeek + 6) % 7;
        return day.AddDays(-offset);
    }

    private async void PreviousClick(object sender, RoutedEventArgs e) => await MoveAsync(-1);

    private async void NextClick(object sender, RoutedEventArgs e) => await MoveAsync(1);

    private async void TodayClick(object sender, RoutedEventArgs e)
    {
        anchor = today;
        await Run(ReloadAsync);
    }

    private async Task MoveAsync(int direction)
    {
        anchor = mode switch
        {
            AgendaMode.Day => anchor.AddDays(direction),
            AgendaMode.Week => anchor.AddDays(7 * direction),
            _ => anchor.AddMonths(direction)
        };

        await Run(ReloadAsync);
    }

    private async void ModeClick(object sender, RoutedEventArgs e)
    {
        var selected = DayModeRadio.IsChecked == true ? AgendaMode.Day
            : WeekModeRadio.IsChecked == true ? AgendaMode.Week
            : AgendaMode.Month;

        if (selected == mode)
        {
            return;
        }

        mode = selected;
        await Run(ReloadAsync);
    }

    private async Task OpenDayAsync(DateOnly day)
    {
        anchor = day;
        mode = AgendaMode.Day;
        DayModeRadio.IsChecked = true;

        // Un formulaire vierge suit le jour choisi : « Nouveau » crée là où l'on regarde.
        if (editingId is null && string.IsNullOrWhiteSpace(TitleTextBox.Text))
        {
            StartDatePicker.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
            EndDatePicker.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        }

        await Run(ReloadAsync);
    }

    // ------------------------------------------------------------------ rendu

    private void Render()
    {
        var (from, to) = DisplayedRange();

        PeriodText.Text = mode switch
        {
            AgendaMode.Day => Capitalize(anchor.ToString("dddd d MMMM yyyy", French)),
            AgendaMode.Week => $"Semaine du {from.ToString("d MMMM", French)} au {to.ToString("d MMMM yyyy", French)}",
            _ => Capitalize(anchor.ToString("MMMM yyyy", French))
        };

        var inRange = items.Count(item => item.LastDay >= from && item.FirstDay <= to);
        CountText.Text = inRange switch
        {
            0 => "Rien sur la période",
            1 => "1 élément sur la période",
            _ => $"{inRange.ToString(CultureInfo.CurrentCulture)} éléments sur la période"
        };

        RenderLegend();

        CalendarGrid.Children.Clear();
        CalendarGrid.RowDefinitions.Clear();
        CalendarGrid.ColumnDefinitions.Clear();

        switch (mode)
        {
            case AgendaMode.Day:
                RenderDay();
                break;
            case AgendaMode.Week:
                RenderWeek(from);
                break;
            default:
                RenderMonth(from);
                break;
        }

        RenderUpcoming();
        RefreshButtons();
    }

    private void RenderLegend()
    {
        LegendPanel.Children.Clear();

        // Les familles, dans l'ordre des sources lisibles : deux sources d'une même famille
        // partagent leur couleur (finances, juridique, RH) et une seule entrée de légende.
        foreach (var family in visibleSources
            .Select(source => (Key: BrushKey(source), Label: FamilyLabel(source)))
            .Distinct())
        {
            var swatch = new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            // Reference au theme, pas couleur copiee : suit la bascule clair / sombre.
            swatch.SetResourceReference(Border.BackgroundProperty, family.Key);

            var label = new TextBlock
            {
                Text = family.Label,
                Style = (Style)FindResource("CaptionText"),
                VerticalAlignment = VerticalAlignment.Center
            };

            var entry = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };
            entry.Children.Add(swatch);
            entry.Children.Add(label);
            LegendPanel.Children.Add(entry);
        }
    }

    private void RenderMonth(DateOnly start)
    {
        for (var column = 0; column < 7; column++)
        {
            CalendarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        CalendarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var row = 0; row < 6; row++)
        {
            CalendarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 96 });
        }

        for (var column = 0; column < 7; column++)
        {
            AddToGrid(DayNameHeader(start.AddDays(column)), 0, column);
        }

        for (var index = 0; index < 42; index++)
        {
            var day = start.AddDays(index);
            var dayItems = ItemsOn(day);

            var panel = new StackPanel();
            panel.Children.Add(DayNumberButton(day, day.ToString("%d", French)));

            foreach (var item in dayItems.Take(MonthCellMaxChips))
            {
                panel.Children.Add(Chip(item, day, compact: true));
            }

            if (dayItems.Count > MonthCellMaxChips)
            {
                var more = new Button
                {
                    Content = $"+{(dayItems.Count - MonthCellMaxChips).ToString(CultureInfo.CurrentCulture)} autres",
                    Style = (Style)FindResource("GhostButton"),
                    MinHeight = 22,
                    Padding = new Thickness(4, 0, 4, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    FontSize = 11.5
                };
                more.Click += async (_, _) => await OpenDayAsync(day);
                panel.Children.Add(more);
            }

            var cell = DayCell(day, panel, otherMonth: day.Month != anchor.Month);
            AddToGrid(cell, 1 + index / 7, index % 7);
        }
    }

    private void RenderWeek(DateOnly monday)
    {
        CalendarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        CalendarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 360 });

        for (var column = 0; column < 7; column++)
        {
            CalendarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var day = monday.AddDays(column);
            var header = DayNumberButton(day, Capitalize(day.ToString("ddd d/MM", French)));
            header.HorizontalAlignment = HorizontalAlignment.Stretch;
            AddToGrid(header, 0, column);

            var panel = new StackPanel();
            var dayItems = ItemsOn(day);

            foreach (var item in dayItems)
            {
                panel.Children.Add(Chip(item, day, compact: false));
            }

            if (dayItems.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "—",
                    Style = (Style)FindResource("CaptionText"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 8, 0, 0)
                });
            }

            AddToGrid(DayCell(day, panel, otherMonth: false), 1, column);
        }
    }

    private void RenderDay()
    {
        CalendarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        CalendarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var panel = new StackPanel();
        var dayItems = ItemsOn(anchor);

        foreach (var item in dayItems)
        {
            panel.Children.Add(DetailedChip(item, anchor));
        }

        if (dayItems.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Rien ce jour-là",
                Style = (Style)FindResource("EmptyStateTitleText"),
                Margin = new Thickness(0, 24, 0, 0)
            });
            panel.Children.Add(new TextBlock
            {
                Text = "Remplissez le formulaire ci-contre pour y noter un rendez-vous.",
                Style = (Style)FindResource("EmptyStateHintText")
            });
        }

        AddToGrid(panel, 0, 0);
    }

    private void RenderUpcoming()
    {
        UpcomingPanel.Children.Clear();
        var shown = 0;

        for (var offset = 0; offset < UpcomingDays; offset++)
        {
            var day = today.AddDays(offset);

            // Une période (absence, événement de plusieurs jours) n'est listée qu'une fois : au
            // premier jour où elle entre dans la fenêtre.
            var dayItems = ItemsOn(day)
                .Where(item => item.FirstDay == day || (offset == 0 && item.FirstDay < day))
                .ToList();

            if (dayItems.Count == 0)
            {
                continue;
            }

            var label = offset switch
            {
                0 => "Aujourd'hui",
                1 => "Demain",
                _ => Capitalize(day.ToString("dddd d MMMM", French))
            };

            UpcomingPanel.Children.Add(new TextBlock
            {
                Text = label,
                Style = (Style)FindResource("LabelText"),
                Margin = new Thickness(0, shown == 0 ? 0 : 10, 0, 4)
            });

            foreach (var item in dayItems)
            {
                UpcomingPanel.Children.Add(DetailedChip(item, day));
                shown++;
            }
        }

        UpcomingEmptyText.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Ce qui occupe un jour : d'abord ce qui n'a pas d'heure (échéances, journées entières), puis
    /// les rendez-vous dans l'ordre de leur heure.
    /// </summary>
    private List<AgendaItem> ItemsOn(DateOnly day) => items
        .Where(item => item.FirstDay <= day && item.LastDay >= day)
        .OrderBy(item => item.HasTime ? 1 : 0)
        .ThenBy(item => item.StartsAt?.TimeOfDay ?? TimeSpan.Zero)
        .ThenBy(item => item.Source)
        .ThenBy(item => item.Title, StringComparer.CurrentCulture)
        .ToList();

    private void AddToGrid(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        CalendarGrid.Children.Add(element);
    }

    private TextBlock DayNameHeader(DateOnly day) => new()
    {
        Text = Capitalize(day.ToString("ddd", French)),
        Style = (Style)FindResource("CaptionText"),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 6)
    };

    private Button DayNumberButton(DateOnly day, string text)
    {
        var button = new Button
        {
            Content = text,
            Style = (Style)FindResource("GhostButton"),
            MinHeight = 24,
            Padding = new Thickness(6, 0, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            FontWeight = day == today ? FontWeights.Bold : FontWeights.SemiBold,
            ToolTip = "Voir ce jour"
        };

        AutomationProperties.SetName(button, "Voir le " + day.ToString("dddd d MMMM yyyy", French));
        button.Click += async (_, _) => await OpenDayAsync(day);
        return button;
    }

    private Border DayCell(DateOnly day, UIElement content, bool otherMonth)
    {
        var cell = new Border
        {
            BorderThickness = new Thickness(0.5),
            Background = Brushes.Transparent,
            Padding = new Thickness(4),
            Child = content
        };

        // Couleurs par reference au theme : la grille suit la bascule clair / sombre.
        cell.SetResourceReference(Border.BorderBrushProperty, "PanelBorderBrush");

        if (day == today)
        {
            cell.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        }
        else if (otherMonth)
        {
            cell.SetResourceReference(Border.BackgroundProperty, "SurfaceSubtleBrush");
        }

        return cell;
    }

    private Button Chip(AgendaItem item, DateOnly day, bool compact)
    {
        var text = new TextBlock
        {
            Text = item.ChipText(day),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap
        };

        return ChipButton(item, text);
    }

    private Button DetailedChip(AgendaItem item, DateOnly day)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = item.ChipText(day),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });

        var second = item.SecondLine();

        if (second is not null)
        {
            panel.Children.Add(new TextBlock { Text = second, TextWrapping = TextWrapping.Wrap, Opacity = 0.92 });
        }

        var button = ChipButton(item, panel);
        button.Padding = new Thickness(8, 4, 8, 4);
        button.Margin = new Thickness(0, 2, 0, 2);
        return button;
    }

    private Button ChipButton(AgendaItem item, object content)
    {
        var button = new Button
        {
            Content = content,
            Style = (Style)FindResource("AgendaChipButton"),
            ToolTip = item.Tooltip()
        };
        button.SetResourceReference(Control.BackgroundProperty, BrushKey(item.Source));

        AutomationProperties.SetName(button, item.Tooltip());
        button.Click += (_, _) => OpenItem(item);
        return button;
    }

    private void OpenItem(AgendaItem item)
    {
        if (item.Event is { } calendarEvent)
        {
            LoadForm(calendarEvent);
            return;
        }

        // Une échéance mène à son écran, par le même chemin que la barre latérale.
        context?.NavigateTo(item.TabIndex);
    }

    // ------------------------------------------------------------------ formulaire

    private void ResetForm(DateOnly day)
    {
        editingId = null;
        FormTitleText.Text = "Nouvel événement";
        TitleTextBox.Text = string.Empty;
        AllDayCheckBox.IsChecked = false;
        StartDatePicker.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        EndDatePicker.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        StartTimeTextBox.Text = "09:00";
        EndTimeTextBox.Text = "10:00";
        LocationTextBox.Text = string.Empty;
        NoteTextBox.Text = string.Empty;
        ReminderComboBox.ItemsSource = StandardReminders;
        ReminderComboBox.SelectedItem = StandardReminders.First(choice => choice.Minutes == 15);
        ApplyAllDay();
        RefreshButtons();
    }

    private void LoadForm(CalendarEventResponse calendarEvent, bool announce = true)
    {
        editingId = calendarEvent.Id;
        FormTitleText.Text = "Modifier l'événement";
        TitleTextBox.Text = calendarEvent.Title;
        AllDayCheckBox.IsChecked = calendarEvent.IsAllDay;
        StartDatePicker.SelectedDate = calendarEvent.FirstDay.ToDateTime(TimeOnly.MinValue);
        EndDatePicker.SelectedDate = (calendarEvent.IsAllDay
            ? calendarEvent.LastDay
            : DateOnly.FromDateTime(calendarEvent.EndsAt.DateTime)).ToDateTime(TimeOnly.MinValue);
        StartTimeTextBox.Text = calendarEvent.StartsAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        EndTimeTextBox.Text = calendarEvent.EndsAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        LocationTextBox.Text = calendarEvent.Location ?? string.Empty;
        NoteTextBox.Text = calendarEvent.Note ?? string.Empty;

        // Un rappel hors de la liste (posé par l'API) reste choisi tel quel.
        var choices = StandardReminders.ToList();

        if (choices.All(choice => choice.Minutes != calendarEvent.ReminderMinutesBefore))
        {
            choices.Add(new ReminderChoice(
                calendarEvent.ReminderMinutesBefore,
                $"{calendarEvent.ReminderMinutesBefore?.ToString(CultureInfo.CurrentCulture)} minutes avant"));
        }

        ReminderComboBox.ItemsSource = choices;
        ReminderComboBox.SelectedItem = choices.First(choice => choice.Minutes == calendarEvent.ReminderMinutesBefore);

        ApplyAllDay();
        RefreshButtons();

        if (announce)
        {
            context?.SetStatus($"Événement « {calendarEvent.Title} » prêt à modifier.");
        }
    }

    private void AllDayCheckBox_Click(object sender, RoutedEventArgs e) => ApplyAllDay();

    private void ApplyAllDay()
    {
        var allDay = AllDayCheckBox.IsChecked == true;
        StartTimeTextBox.IsEnabled = !allDay;
        EndTimeTextBox.IsEnabled = !allDay;
        EndDateLabel.Text = allDay ? "Dernier jour (inclus)" : "Fin";
    }

    private void FormText_Changed(object sender, TextChangedEventArgs e) => RefreshButtons();

    private void DatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Une fin avant le début suit le début : c'est presque toujours ce qu'on voulait dire.
        if (StartDatePicker.SelectedDate is { } start
            && EndDatePicker.SelectedDate is { } end
            && end < start)
        {
            EndDatePicker.SelectedDate = start;
        }

        RefreshButtons();
    }

    private void NewClick(object sender, RoutedEventArgs e)
    {
        ResetForm(mode == AgendaMode.Day ? anchor : today);
        TitleTextBox.Focus();
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null)
        {
            return;
        }

        if (!TryBuildRequest(out var request, out var error))
        {
            current.SetStatus(error, isError: true);
            return;
        }

        var id = editingId;

        await Run(async () =>
        {
            var saved = id is { } existing
                ? await current.ApiClient.UpdateCalendarEventAsync(current.ApiBaseUrl, existing, request)
                : await current.ApiClient.CreateCalendarEventAsync(current.ApiBaseUrl, request);

            await ReloadAsync();
            LoadForm(saved, announce: false);

            current.SetStatus(id is null
                ? $"Événement « {saved.Title} » ajouté à votre agenda."
                : $"Événement « {saved.Title} » modifié.");
        });

        // Après l'appel, pas pendant : le compteur ne chevauche jamais un appel de l'opérateur.
        remindersChanged?.Invoke();
    }

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || editingId is not { } id)
        {
            return;
        }

        if (!Confirm(
                $"Supprimer « {TitleTextBox.Text.Trim()} » de votre agenda ? La suppression est définitive.",
                "Supprimer l'événement"))
        {
            return;
        }

        await Run(async () =>
        {
            var deleted = await current.ApiClient.DeleteCalendarEventAsync(current.ApiBaseUrl, id);
            ResetForm(mode == AgendaMode.Day ? anchor : today);
            await ReloadAsync();
            current.SetStatus($"Événement « {deleted.Title} » supprimé.");
        });

        remindersChanged?.Invoke();
    }

    private bool TryBuildRequest(out CalendarEventRequest request, out string error)
    {
        request = null!;
        error = string.Empty;

        var title = TitleTextBox.Text.Trim();

        if (title.Length == 0)
        {
            error = "Donnez un titre à l'événement.";
            return false;
        }

        if (StartDatePicker.SelectedDate is not { } startDate || EndDatePicker.SelectedDate is not { } endDate)
        {
            error = "Choisissez la date de début et la date de fin.";
            return false;
        }

        var allDay = AllDayCheckBox.IsChecked == true;
        var startTime = TimeOnly.MinValue;
        var endTime = TimeOnly.MinValue;

        if (!allDay)
        {
            if (!TryParseTime(StartTimeTextBox.Text, out startTime) || !TryParseTime(EndTimeTextBox.Text, out endTime))
            {
                error = "Les heures s'écrivent HH:mm, par exemple 09:30.";
                return false;
            }
        }

        var startsAt = AlgiersInstant(DateOnly.FromDateTime(startDate), startTime);
        var endsAt = AlgiersInstant(DateOnly.FromDateTime(endDate), endTime);

        if (endsAt < startsAt)
        {
            error = "La fin précède le début.";
            return false;
        }

        var reminder = (ReminderComboBox.SelectedItem as ReminderChoice)?.Minutes;

        request = new CalendarEventRequest(
            title,
            startsAt,
            endsAt,
            allDay,
            string.IsNullOrWhiteSpace(LocationTextBox.Text) ? null : LocationTextBox.Text.Trim(),
            string.IsNullOrWhiteSpace(NoteTextBox.Text) ? null : NoteTextBox.Text.Trim(),
            reminder);

        return true;
    }

    private static bool TryParseTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(
            text.Trim(),
            ["HH:mm", "H:mm", "HH'h'mm", "H'h'mm", "HH'h'", "H'h'"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time);

    /// <summary>Un jour et une heure d'Alger, en instant.</summary>
    private static DateTimeOffset AlgiersInstant(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, BusinessClock.Zone.GetUtcOffset(local));
    }

    // ------------------------------------------------------------------ transverse

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        RefreshButtons();

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            RefreshButtons();
        }
    }

    private void RefreshButtons()
    {
        SaveButton.IsEnabled = !busy && !string.IsNullOrWhiteSpace(TitleTextBox.Text);
        DeleteButton.IsEnabled = !busy && editingId is not null;
        NewButton.IsEnabled = !busy;
        PreviousButton.IsEnabled = !busy;
        NextButton.IsEnabled = !busy;
        TodayButton.IsEnabled = !busy;
    }

    // Gabarit de confirmation des actes engageants : fenêtre propriétaire, icône d'avertissement,
    // défaut sur Non - la touche Entrée ne suffit jamais à engager l'action.
    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];

    /// <summary>
    /// La couleur d'une source : les barres du planning, déjà posées pour les deux apparences.
    /// Une famille, une couleur - les finances, le juridique et les RH ont chacun deux sources.
    /// </summary>
    internal static string BrushKey(AgendaSourceKind source) => source switch
    {
        AgendaSourceKind.Personal => "PlanningBarConfirmedBrush",
        AgendaSourceKind.Anomaly => "PlanningBarOutOfOrderBrush",
        AgendaSourceKind.Instruction => "PlanningBarOverbookingBrush",
        AgendaSourceKind.WorkOrder => "PlanningBarOutOfServiceBrush",
        AgendaSourceKind.ComplianceDeadline or AgendaSourceKind.SupplierContract => "PlanningBarOptionBrush",
        AgendaSourceKind.SupplierInvoice or AgendaSourceKind.PaymentOrder => "PlanningBarGuaranteedBrush",
        AgendaSourceKind.MiceEvent => "PlanningBarCheckedInBrush",
        AgendaSourceKind.Absence or AgendaSourceKind.FixedTermContractEnd => "PlanningBarCheckedOutBrush",
        _ => "PlanningBarCheckedOutBrush"
    };

    internal static string FamilyLabel(AgendaSourceKind source) => source switch
    {
        AgendaSourceKind.Personal => "Mes événements",
        AgendaSourceKind.Anomaly => "Anomalies",
        AgendaSourceKind.Instruction => "Instructions",
        AgendaSourceKind.WorkOrder => "Maintenance",
        AgendaSourceKind.ComplianceDeadline or AgendaSourceKind.SupplierContract => "Juridique et contrats",
        AgendaSourceKind.SupplierInvoice or AgendaSourceKind.PaymentOrder => "Factures et paiements",
        AgendaSourceKind.MiceEvent => "Événements MICE",
        AgendaSourceKind.Absence or AgendaSourceKind.FixedTermContractEnd => "Ressources humaines",
        _ => source.ToString()
    };

    private enum AgendaMode
    {
        Day,
        Week,
        Month
    }

    private sealed record ReminderChoice(int? Minutes, string Label);

    /// <summary>Une ligne de l'agenda, événement personnel ou échéance, rangée par jours.</summary>
    private sealed record AgendaItem(
        AgendaSourceKind Source,
        Guid Id,
        string Title,
        string? Detail,
        DateOnly FirstDay,
        DateOnly LastDay,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt,
        bool IsLate,
        int TabIndex,
        CalendarEventResponse? Event)
    {
        public bool HasTime => Event is { IsAllDay: false };

        public static AgendaItem From(CalendarEventResponse calendarEvent) => new(
            AgendaSourceKind.Personal,
            calendarEvent.Id,
            calendarEvent.Title,
            calendarEvent.Location,
            calendarEvent.FirstDay,
            calendarEvent.LastDay,
            calendarEvent.StartsAt,
            calendarEvent.EndsAt,
            false,
            0,
            calendarEvent);

        public static AgendaItem From(AgendaDeadlineResponse deadline) => new(
            deadline.Source,
            deadline.SourceId,
            deadline.Title,
            deadline.Detail,
            deadline.Day,
            deadline.LastDay,
            null,
            null,
            deadline.IsLate,
            deadline.TabIndex,
            null);

        /// <summary>Le texte de la pastille un jour donné : l'heure si elle compte ce jour-là.</summary>
        public string ChipText(DateOnly day)
        {
            var prefix = IsLate ? "En retard · " : string.Empty;

            if (HasTime && StartsAt is { } start && DateOnly.FromDateTime(start.DateTime) == day)
            {
                return $"{prefix}{start:HH:mm} {Title}";
            }

            return prefix + Title;
        }

        public string? SecondLine()
        {
            var parts = new List<string>();

            if (Event is { } calendarEvent)
            {
                parts.Add(calendarEvent.IsAllDay
                    ? FirstDay == LastDay ? "Journée entière" : $"Du {FirstDay:dd/MM} au {LastDay:dd/MM}"
                    : $"{calendarEvent.StartsAt:HH:mm} – {calendarEvent.EndsAt:HH:mm}");
            }
            else if (FirstDay != LastDay)
            {
                parts.Add($"Du {FirstDay:dd/MM} au {LastDay:dd/MM}");
            }

            if (!string.IsNullOrWhiteSpace(Detail))
            {
                parts.Add(Detail);
            }

            if (Event is { ReminderAt: { } reminder })
            {
                parts.Add($"Rappel {reminder:dd/MM HH:mm}");
            }

            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }

        public string Tooltip()
        {
            var origin = Event is null
                ? $"{FamilyLabel(Source)} — cliquer pour ouvrir l'écran d'origine"
                : "Mon événement — cliquer pour le modifier";

            var second = SecondLine();
            return second is null ? $"{ChipText(FirstDay)}\n{origin}" : $"{ChipText(FirstDay)}\n{second}\n{origin}";
        }
    }
}
