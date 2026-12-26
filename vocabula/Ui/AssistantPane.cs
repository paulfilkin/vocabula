using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using Vocabula.Ai;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The Assistant pane (TDD 12), the body of the Assistant's folding panel: the model in use, the conversation, approval
/// cards, lists of entries found, what each request changed with Revert, and the box to type a request.  Built in code
/// like the other panels, ported from Mycelia's; each chat item is drawn again when it changes.  Enter sends and
/// Shift+Enter starts a new line, as in a search box (not commands); Esc in the box stops a request.
/// </summary>
public sealed class AssistantPane : Border
{
    private readonly AssistantSession _session;
    private readonly AssistantSettings _settings;
    private readonly Action _openSettings;
    private readonly StackPanel _items = new() { Margin = new Thickness(14, 10, 14, 14) };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _modelLine = UiKit.Text("", "Caption");
    private readonly TextBlock _toolsLine = UiKit.Text("", "Caption");
    private readonly TextBlock _costLine = UiKit.Text("", "Caption");
    private readonly Border _keyBanner;
    private readonly TextBlock _busy = UiKit.Text("", "Caption");
    // How long the request has taken, beside the busy line; not announced, as it changes every second (#28).
    private readonly TextBlock _elapsed = UiKit.Text("", "Caption");
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _busySince;
    // Set prices, beside the cost line when the model has no price (#28).
    private readonly Button _setPrices;
    private readonly TextBox _input;
    private readonly Button _send;
    private readonly Dictionary<ChatItem, ContentControl> _hosts = [];
    private readonly Dictionary<ChatItem, Action> _handlers = [];
    private readonly HashSet<ChatItem> _expanded = [];

    public AssistantPane(AssistantSession session, AssistantSettings settings, Action openSettings)
    {
        _session = session;
        _settings = settings;
        _openSettings = openSettings;
        var root = new DockPanel();

        // The panel header's buttons; the header itself belongs to the FoldPanel.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(UiKit.IconButton("Copy", Strings.Asst_CopyConversation, (_, _) => CopyConversation(), 15));
        // A new conversation, not a bin: the bin elsewhere deletes entries, and this forgets only the conversation.
        buttons.Children.Add(UiKit.IconButton("NewChat", Strings.Asst_NewConversationTip, (_, _) => ClearConversation(), 15));
        Tools = buttons;

        // Under the header: the model and the tools on offer.
        var info = new StackPanel { Margin = new Thickness(14, 8, 14, 8) };
        // The service and model are left-to-right data, kept in order in Arabic and Hebrew (TDD 6.2).
        info.Children.Add(_modelLine.LeftToRight());
        info.Children.Add(_toolsLine);
        // What the conversation has used and cost so far (#16), and Set prices when the model has none (#28).
        _costLine.TextWrapping = TextWrapping.Wrap;
        _setPrices = UiKit.Button("GhostButton", Strings.Cost_SetPrices, (_, _) => _openSettings());
        _setPrices.Padding = new Thickness(6, 0, 6, 0);
        _setPrices.HorizontalAlignment = HorizontalAlignment.Left;
        _setPrices.Margin = new Thickness(-6, 2, 0, 0);
        info.Children.Add(_costLine);
        info.Children.Add(_setPrices);
        DockPanel.SetDock(info, Dock.Top);
        root.Children.Add(info);

        // No key yet: say where to add one.
        var bannerText = new TextBlock { Text = Strings.Asst_SetUpBanner, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
            .Themed(TextBlock.ForegroundProperty, "Ink");
        var bannerButton = UiKit.Button("GhostButton", Strings.Opt_Title, (_, _) => _openSettings());
        DockPanel.SetDock(bannerButton, Dock.Right);
        _keyBanner = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 6, 6),
            Margin = new Thickness(14, 0, 14, 8),
            Child = new DockPanel { Children = { bannerButton, bannerText } },
        }.Themed(BackgroundProperty, "WarningSoft").Themed(BorderBrushProperty, "Warning");
        DockPanel.SetDock(_keyBanner, Dock.Top);
        root.Children.Add(_keyBanner);
        var divider = new Border { Height = 1 }.Themed(BackgroundProperty, "Border");
        DockPanel.SetDock(divider, Dock.Top);
        root.Children.Add(divider);

        // The box to type in, with Send (Stop while a request runs).
        var footer = new DockPanel { Margin = new Thickness(12, 10, 12, 10) };
        var busyLine = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _elapsed.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_elapsed, Dock.Right);
        busyLine.Children.Add(_elapsed);
        busyLine.Children.Add(_busy);
        DockPanel.SetDock(busyLine, Dock.Top);
        footer.Children.Add(busyLine);
        _clock.Tick += (_, _) => ShowElapsed();
        _send = new Button { Style = UiKit.Res<Style>("PrimaryButton"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Height = 36, MinWidth = 44 };
        _send.Click += (_, _) => SendOrStop();
        DockPanel.SetDock(_send, Dock.Right);
        footer.Children.Add(_send);
        _input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 56,
            MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            ToolTip = Strings.Asst_InputTip,
        };
        AutomationProperties.SetName(_input, Strings.Asst_InputName);
        AutomationProperties.SetHelpText(_input, Strings.Asst_InputTip);
        // Enter sends and Shift+Enter starts a new line; Esc stops a request.  Like the search box's Enter and Esc, these
        // belong to the box and aren't commands in the shortcut table (TDD 4.4).
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                if (!_session.IsBusy) SendOrStop();
            }
            else if (e.Key == Key.Escape && _session.IsBusy)
            {
                e.Handled = true;
                _session.Stop();
            }
        };
        footer.Children.Add(_input);
        // Send is docked first for the layout, but the box comes first for the Tab key.
        KeyboardNavigation.SetTabNavigation(footer, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(_input, 0);
        KeyboardNavigation.SetTabIndex(_send, 1);
        var footerBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer }.Themed(BorderBrushProperty, "Border");
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        _scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _items, Focusable = false };
        AutomationProperties.SetName(_scroller, Strings.Asst_Conversation);
        root.Children.Add(_scroller);
        Child = root;

        _session.Items.CollectionChanged += OnItemsChanged;
        _session.BusyChanged += OnBusyChanged;
        RebuildItems();
        Refresh();
    }

    /// <summary>Copy and New conversation, for the panel header.</summary>
    public FrameworkElement Tools { get; }

    /// <summary>Says something in the status bar, which screen readers read out (set by the main window).</summary>
    public Action<string>? Announce { get; set; }

    public void FocusInput() => Dispatcher.BeginInvoke(() => _input.Focus(), DispatcherPriority.Input);

    /// <summary>The header lines, the key banner and the Send or Stop button.</summary>
    public void Refresh()
    {
        _modelLine.Text = _settings.ModelLine;
        _toolsLine.Text = _session.ToolsSummary;
        _costLine.Text = _session.SpentLine;
        _costLine.Visibility = _costLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _keyBanner.Visibility = _settings.HasKey ? Visibility.Collapsed : Visibility.Visible;
        _setPrices.Visibility = _session.PriceMissing && _costLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _busy.Text = _session.BusyText;
        _busy.Visibility = _session.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        ShowElapsed();
        _send.Content = _session.IsBusy ? UiKit.IconText("Stop", Strings.Asst_Stop, 14) : UiKit.Icon("Send", 16);
        var tip = _session.IsBusy ? Strings.Asst_StopTip : Strings.Asst_SendTip;
        _send.ToolTip = tip;
        AutomationProperties.SetName(_send, _session.IsBusy ? Strings.Asst_Stop : Strings.Asst_Send);
        AutomationProperties.SetHelpText(_send, tip);
    }

    private bool _wasBusy;

    /// <summary>The seconds a request has taken, from two seconds on, while it runs.</summary>
    private void ShowElapsed()
    {
        var seconds = (int)(DateTime.UtcNow - _busySince).TotalSeconds;
        _elapsed.Text = _session.IsBusy && seconds >= 2 ? string.Format(CultureInfo.CurrentCulture, Strings.Asst_BusyElapsed, seconds) : "";
        _elapsed.Visibility = _elapsed.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnBusyChanged()
    {
        // The clock starts with a request and stops with it.
        if (_session.IsBusy && !_wasBusy)
        {
            _busySince = DateTime.UtcNow;
            _clock.Start();
        }
        if (!_session.IsBusy) _clock.Stop();
        Refresh();
        // The end of a request, for screen readers: the reply is in the pane.
        if (_wasBusy && !_session.IsBusy) Announce?.Invoke(Strings.Asst_ReplyReady);
        _wasBusy = _session.IsBusy;
    }

    private void SendOrStop()
    {
        if (_session.IsBusy)
        {
            _session.Stop();
            return;
        }
        var text = _input.Text;
        if (text.Trim().Length == 0) return;
        _input.Clear();
        _ = _session.SendAsync(text);
    }

    private void ClearConversation()
    {
        if (_session.IsBusy || _session.Items.Count == 0) return;
        if (MessageDialog.Show(Window.GetWindow(this), Strings.Asst_ClearPrompt, Strings.Assistant_Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            _session.ClearConversation();
    }

    private void CopyConversation()
    {
        if (_session.Items.Count == 0) return;
        try { Clipboard.SetText(_session.ConversationText()); }
        catch (System.Runtime.InteropServices.COMException) { /* the clipboard is busy; the person can try again */ }
    }

    // ---- The conversation ----

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null && _hosts.Count > 0)
        {
            foreach (ChatItem item in e.NewItems) AddHost(item);
            ScrollToEnd();
            return;
        }
        RebuildItems();
    }

    private void RebuildItems()
    {
        foreach (var (item, handler) in _handlers) item.Changed -= handler;
        _handlers.Clear();
        _hosts.Clear();
        _expanded.Clear();
        _items.Children.Clear();
        if (_session.Items.Count == 0)
        {
            var empty = UiKit.EmptyState("Assistant", Strings.Asst_EmptyHeading, Strings.Asst_EmptyText);
            empty.Margin = new Thickness(0, 40, 0, 0);
            _items.Children.Add(empty);
            return;
        }
        foreach (var item in _session.Items) AddHost(item);
        ScrollToEnd();
    }

    private void AddHost(ChatItem item)
    {
        if (_hosts.Count == 0) _items.Children.Clear();
        var host = new ContentControl { Content = Render(item), Focusable = false };
        _hosts[item] = host;
        // Items change on the UI thread (the session runs there); redraw once the change has finished.
        Action handler = () => Dispatcher.BeginInvoke(() =>
        {
            if (!_hosts.ContainsKey(item)) return;
            var hadFocus = host.IsKeyboardFocusWithin;
            host.Content = Render(item);
            // A card answered with the keyboard: the focus stays in the conversation, on the card's line.
            if (hadFocus && host.Content is FrameworkElement drawn) FocusFirst(drawn);
            // A streamed reply (Ollama) grows as it is written: keep its end in view.
            if (item is AssistantMessage && _session.Items.Count > 0 && _session.Items[^1] == item) ScrollToEnd();
        });
        _handlers[item] = handler;
        item.Changed += handler;
        _items.Children.Add(host);
    }

    private void FocusFirst(FrameworkElement element) =>
        Dispatcher.BeginInvoke(() => element.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), DispatcherPriority.Input);

    private void ScrollToEnd() => Dispatcher.BeginInvoke(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);

    private FrameworkElement Render(ChatItem item) => item switch
    {
        UserMessage user => RenderUser(user),
        AssistantMessage assistant => RenderAssistant(assistant),
        NoticeMessage notice => RenderNotice(notice),
        ToolActivity tool => RenderTool(tool),
        ApprovalRequest approval => RenderApproval(approval),
        EntryList list => RenderEntries(list),
        ServerMessage message => RenderServerMessage(message),
        ChangesMade changes => RenderChanges(changes),
        _ => new Border(),
    };

    private static Path Glyph(string icon, string brush, double size = 14)
    {
        var glyph = UiKit.Icon(icon, size);
        glyph.SetResourceReference(Shape.StrokeProperty, brush);
        glyph.Margin = new Thickness(0, 1, 7, 0);
        glyph.VerticalAlignment = VerticalAlignment.Top;
        return glyph;
    }

    private static System.Windows.Documents.Run Run(string text, string brush, bool bold = false)
    {
        var run = new System.Windows.Documents.Run(text);
        if (bold) run.FontWeight = FontWeights.SemiBold;
        run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, brush);
        return run;
    }

    private static TextBlock Small(string text, string brush = "Muted") =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 }.Themed(TextBlock.ForegroundProperty, brush);

    private static FrameworkElement RenderUser(UserMessage user)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(36, 6, 0, 6) };
        var text = new TextBox
        {
            Text = user.Text,
            TextWrapping = TextWrapping.Wrap,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
        }.Themed(Control.ForegroundProperty, "Ink");
        AutomationProperties.SetName(text, Strings.Asst_You);
        panel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 7, 11, 8),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = text,
        }.Themed(BackgroundProperty, "BrandSoft"));
        if (user.Context.Length > 0)
        {
            var context = Small(user.Context);
            context.FontSize = 11;
            context.HorizontalAlignment = HorizontalAlignment.Right;
            context.Margin = new Thickness(0, 3, 2, 0);
            panel.Children.Add(context);
        }
        return panel;
    }

    private static FrameworkElement RenderAssistant(AssistantMessage message)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        // Replies are read left to right in any interface, as the model writes them (as in the update window, TDD 10).
        var text = new ChatText(message.Text);
        AutomationProperties.SetName(text, Strings.Assistant_Title);
        panel.Children.Add(text);
        var copy = new Button { Style = UiKit.Res<Style>("GhostButton"), Content = Strings.Asst_Copy, FontSize = 12, Padding = new Thickness(6, 2, 6, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 2, 0, 0), ToolTip = Strings.Asst_CopyTip };
        AutomationProperties.SetName(copy, Strings.Asst_CopyTip);
        copy.Click += (_, _) =>
        {
            try { ChatText.CopyFormatted(message.Text); }
            catch (System.Runtime.InteropServices.COMException) { return; }
            copy.Content = Strings.Asst_Copied;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); copy.Content = Strings.Asst_Copy; };
            timer.Start();
        };
        panel.Children.Add(copy);
        return panel;
    }

    private static FrameworkElement RenderNotice(NoticeMessage notice)
    {
        var brush = notice.IsError ? "Danger" : "Muted";
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(Glyph(notice.IsError ? "Warning" : "Info", brush));
        // Selectable, so an error can be copied.
        row.Children.Add(new TextBox { Text = notice.Text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), TextWrapping = TextWrapping.Wrap, FontSize = 12 }
            .Themed(Control.ForegroundProperty, brush));
        return row;
    }

    private FrameworkElement RenderTool(ToolActivity tool)
    {
        var (icon, brush) = tool.State switch
        {
            ToolActivityState.Done => ("Check", "Brand"),
            ToolActivityState.Failed => ("Warning", "Danger"),
            ToolActivityState.Declined => ("Close", "Muted"),
            _ => ("Update", "Muted"),
        };
        var expanded = _expanded.Contains(tool);
        var row = new DockPanel();
        row.Children.Add(Glyph(icon, brush));
        var arrow = UiKit.Icon("ArrowRight", 12);
        arrow.SetResourceReference(Shape.StrokeProperty, "Subtle");
        arrow.RenderTransformOrigin = new Point(0.5, 0.5);
        arrow.RenderTransform = new RotateTransform(expanded ? 90 : 0);
        DockPanel.SetDock(arrow, Dock.Right);
        row.Children.Add(arrow);
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, ToolTip = tool.Summary };
        text.Inlines.Add(Run(tool.Title, "Ink", bold: true));
        var after = tool.Program is { } program ? $"  ·  {LanguageManager.Data(program)}  ·  {tool.Summary}" : $"  ·  {tool.Summary}";
        text.Inlines.Add(Run(after, "Muted"));
        row.Children.Add(text);

        // The line is a button that shows or hides what was sent and what came back, so the keyboard reaches it too.
        var toggle = new Button
        {
            Style = UiKit.Res<Style>("GhostButton"),
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 6, 9, 6),
            ToolTip = Strings.Asst_ToolDetailsTip,
        };
        AutomationProperties.SetName(toggle, $"{tool.Title}, {tool.Summary}");
        AutomationProperties.SetHelpText(toggle, Strings.Asst_ToolDetailsTip);
        toggle.Click += (_, _) =>
        {
            if (!_expanded.Remove(tool)) _expanded.Add(tool);
            if (_hosts.TryGetValue(tool, out var host))
            {
                host.Content = Render(tool);
                if (host.Content is FrameworkElement drawn) FocusFirst(drawn);
            }
        };
        var panel = new StackPanel();
        panel.Children.Add(toggle);
        if (expanded)
        {
            panel.Children.Add(Details(Strings.Asst_Arguments, tool.Arguments));
            if (tool.Result.Length > 0) panel.Children.Add(Details(Strings.Asst_Result, tool.Result));
        }
        return new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 3, 0, 3),
            Child = panel,
        }.Themed(BackgroundProperty, "SurfaceAlt").Themed(BorderBrushProperty, "Border");
    }

    private FrameworkElement RenderApproval(ApprovalRequest approval)
    {
        var panel = new StackPanel();
        var heading = approval.Program is { } program
            ? string.Format(approval.IsPending ? Strings.Asst_ProgramAsks : Strings.Asst_ProgramAsked, LanguageManager.Data(program))
            : approval.IsPending ? Strings.Asst_AllowThis : Strings.Asst_Asked;
        panel.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink"));
        panel.Children.Add(new TextBlock { Text = approval.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Ink"));
        var title = Small(approval.Title);
        title.Margin = new Thickness(0, 3, 0, 0);
        panel.Children.Add(title);
        var expanded = _expanded.Contains(approval);
        var toggle = new Button
        {
            Style = UiKit.Res<Style>("GhostButton"),
            Content = expanded ? Strings.Asst_HideDetails : Strings.Asst_ShowDetails,
            FontSize = 12,
            Padding = new Thickness(6, 2, 6, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(-6, 4, 0, 0),
        };
        toggle.Click += (_, _) =>
        {
            if (!_expanded.Remove(approval)) _expanded.Add(approval);
            if (_hosts.TryGetValue(approval, out var host)) host.Content = Render(approval);
        };
        panel.Children.Add(toggle);
        if (expanded) panel.Children.Add(Details(Strings.Asst_Arguments, approval.Arguments));
        if (approval.IsPending)
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            void Answer(string style, string text, bool allowed, bool always, string? tip = null)
            {
                var b = UiKit.Button(style, text, (_, _) => approval.Answer(allowed, always), tooltip: tip);
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Padding = new Thickness(12, 4, 12, 4);
                // Screen readers hear what is being allowed with the button, as with vocabula's message box (TDD 6.4).
                AutomationProperties.SetHelpText(b, approval.Description);
                buttons.Children.Add(b);
            }
            Answer("PrimaryButton", Strings.Asst_Allow, true, false);
            if (approval.CanAlwaysAllow) Answer("SecondaryButton", Strings.Asst_AlwaysAllow, true, true, Strings.Asst_AlwaysAllowTip);
            Answer("SecondaryButton", Strings.Asst_Decline, false, false);
            panel.Children.Add(buttons);
        }
        else
        {
            var outcome = Small(approval.Outcome);
            outcome.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(outcome);
        }
        var card = new NamedGroup(heading) { Content = panel };
        return new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11, 8, 11, 9),
            Margin = new Thickness(0, 4, 0, 4),
            Child = card,
        }.Themed(BackgroundProperty, approval.IsPending ? "WarningSoft" : "SurfaceAlt").Themed(BorderBrushProperty, approval.IsPending ? "Warning" : "Border");
    }

    /// <summary>The entries a search found, each with Open, which shows it in the Terms panel; Show all past the first ten.</summary>
    private FrameworkElement RenderEntries(EntryList list)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = list.Heading, FontWeight = FontWeights.SemiBold, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) }
            .Themed(TextBlock.ForegroundProperty, "Ink"));
        foreach (var row in list.Shown)
        {
            var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            var open = new Button { Style = UiKit.Res<Style>("GhostButton"), Content = Strings.Asst_Open, FontSize = 12, Padding = new Thickness(6, 1, 6, 1), ToolTip = Strings.Asst_OpenTip };
            AutomationProperties.SetName(open, string.Format(Strings.Asst_OpenName, row.Term));
            open.Click += (_, _) => list.Open?.Invoke(row);
            DockPanel.SetDock(open, Dock.Right);
            line.Children.Add(open);
            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            text.Inlines.Add(Run(row.Term, "Ink", bold: true));
            if (row.Detail.Length > 0)
                text.Inlines.Add(Run("  " + row.Detail, "Muted"));
            text.ToolTip = row.Detail.Length > 0 ? $"{row.Term}, {row.Detail}" : row.Term;
            line.Children.Add(text);
            panel.Children.Add(line);
        }
        if (list.HasMore)
        {
            var more = new Button
            {
                Style = UiKit.Res<Style>("GhostButton"),
                Content = string.Format(CultureInfo.CurrentCulture, Strings.Asst_ShowAll, list.Rows.Count),
                FontSize = 12,
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-6, 2, 0, 0),
            };
            more.Click += (_, _) => list.ShowAll = true;
            panel.Children.Add(more);
        }
        return new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 6, 7),
            Margin = new Thickness(0, 3, 0, 3),
            Child = new NamedGroup(list.Heading) { Content = panel },
        }.Themed(BackgroundProperty, "Surface").Themed(BorderBrushProperty, "Border");
    }

    /// <summary>
    /// What an MCP server marked for the person (#139), formatted as a reply but in a frame headed with the server's name,
    /// so it isn't taken for vocabula's or the Assistant's own words; Show all past the beginning.
    /// </summary>
    private static FrameworkElement RenderServerMessage(ServerMessage message)
    {
        var heading = string.Format(CultureInfo.CurrentCulture, Strings.Asst_FromServer, LanguageManager.Data(message.Server));
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) }
            .Themed(TextBlock.ForegroundProperty, "Muted"));
        foreach (var part in message.Shown)
        {
            var text = new ChatText(part)
            {
                Margin = new Thickness(0, 0, 0, 4),
                // The text's own direction: English in the Arabic interface had its figures out of order ("20 of 14").
                FlowDirection = LanguageManager.DirectionOfText(part, FlowDirection.LeftToRight),
            };
            AutomationProperties.SetName(text, heading);
            panel.Children.Add(text);
        }
        if (message.HasMore)
        {
            var more = new Button
            {
                Style = UiKit.Res<Style>("GhostButton"),
                Content = Strings.Asst_ShowAllText,
                FontSize = 12,
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-6, 2, 0, 0),
            };
            more.Click += (_, _) => message.ShowAll = true;
            panel.Children.Add(more);
        }
        return new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 3, 0, 3),
            Child = new NamedGroup(heading) { Content = panel },
        }.Themed(BackgroundProperty, "Surface").Themed(BorderBrushProperty, "Border");
    }

    /// <summary>What a request changed, a line each, with Revert while the changes can still be put back.</summary>
    private static FrameworkElement RenderChanges(ChangesMade changes)
    {
        var panel = new StackPanel();
        var heading = new DockPanel();
        heading.Children.Add(Glyph("Edit", "Brand"));
        if (changes.CanRevert)
        {
            var revert = new Button
            {
                Style = UiKit.Res<Style>("GhostButton"),
                Content = UiKit.IconText("Undo", Strings.Asst_Revert, 13),
                FontSize = 12,
                Padding = new Thickness(6, 2, 6, 2),
                ToolTip = Strings.Asst_RevertTip,
            };
            // Revert's arrow points back the way the interface reads.
            if (revert.Content is StackPanel { Children: [Path undo, ..] }) undo.FlowDirection = LanguageManager.Direction;
            AutomationProperties.SetName(revert, Strings.Asst_Revert);
            AutomationProperties.SetHelpText(revert, Strings.Asst_RevertTip);
            revert.Click += (_, _) => changes.Revert();
            DockPanel.SetDock(revert, Dock.Right);
            heading.Children.Add(revert);
        }
        heading.Children.Add(new TextBlock { Text = Strings.Asst_ChangesMade, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
            .Themed(TextBlock.ForegroundProperty, "Ink"));
        panel.Children.Add(heading);
        foreach (var line in changes.Lines)
        {
            var text = Small("• " + line, "Ink");
            text.Margin = new Thickness(21, 2, 0, 0);
            panel.Children.Add(text);
        }
        if (changes.Outcome is { } outcome)
        {
            var text = Small(outcome);
            text.Margin = new Thickness(21, 4, 0, 0);
            panel.Children.Add(text);
        }
        return new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 6, 0, 0),
            Margin = new Thickness(0, 4, 0, 4),
            Child = new NamedGroup(Strings.Asst_ChangesMade) { Content = panel },
        }.Themed(BorderBrushProperty, "Border");
    }

    private static FrameworkElement Details(string label, string text)
    {
        var panel = new StackPanel { Margin = new Thickness(9, 2, 9, 8) };
        panel.Children.Add(new TextBlock { Text = label, Style = UiKit.Res<Style>("SectionLabel"), Margin = new Thickness(0, 0, 0, 2) });
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            // Arguments and results are JSON, read left to right in any interface.
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetName(box, label);
        panel.Children.Add(box);
        return panel;
    }
}
