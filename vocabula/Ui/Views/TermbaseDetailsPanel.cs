using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Termbase details panel (TDD 4): for the termbase chosen in the Termbases panel, its name, file, description,
/// entry, language and field counts, each language with its term count, each field with its type, and anything wrong
/// with the file; for an .sdltb, that Vocabula works on a copy, whether it has unsaved changes, and the two ways to save
/// it.  With "All open termbases", one section per termbase.
/// </summary>
public sealed class TermbaseDetailsPanel : ContentControl
{
    private readonly OpenTermbases _termbases;
    private readonly TermbaseSelection _selection;
    private readonly TermbaseActions _actions;
    private readonly TermbaseTools _tools;
    private readonly StackPanel _sections = new() { Margin = new Thickness(16, 12, 16, 16) };
    private readonly ScrollViewer _scroll;

    /// <param name="tools">A termbase's definition, duplicates and compacting; set by the workspace, which checks no entry is being edited.</param>
    public TermbaseDetailsPanel(OpenTermbases termbases, TermbaseSelection selection, TermbaseActions actions, TermbaseTools tools)
    {
        _termbases = termbases;
        _selection = selection;
        _actions = actions;
        _tools = tools;
        Focusable = false;
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _sections };
        selection.Changed += Refresh;
        // Raised on whichever thread saved the entry.
        termbases.SavedStateChanged += _ => Dispatcher.BeginInvoke(Refresh);
        // The entry and term counts after entries were added or deleted, for the termbase shown (#27).
        termbases.SummaryChanged += t => { if (selection.Current is null || selection.Current == t) Refresh(); };
        // Save to Trados Cloud and Refresh show Stop while they work (TDD 13.3).
        actions.CloudBusyChanged += Refresh;
        LanguageFlag.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        _sections.Children.Clear();
        var shown = _selection.IsAll ? _termbases.Items.ToList() : _selection.Current is { } one ? [one] : [];
        if (shown.Count == 0)
        {
            Content = UiKit.EmptyState("Info", Strings.Tbd_EmptyTitle, Strings.Tbd_EmptyText);
            return;
        }
        for (var i = 0; i < shown.Count; i++)
        {
            if (i > 0)
            {
                var rule = new Border { Height = 1, Margin = new Thickness(0, 16, 0, 16) };
                rule.SetResourceReference(Border.BackgroundProperty, "Border");
                _sections.Children.Add(rule);
            }
            _sections.Children.Add(Section(shown[i]));
        }
        Content = _scroll;
    }

    private FrameworkElement Section(OpenTermbase t)
    {
        var s = t.Summary;
        var body = new StackPanel();
        body.Children.Add(UiKit.Text(s.Name, "H2").OwnDirection());
        var file = UiKit.Text(t.Place, "Caption");
        if (!t.IsCloud) file.LeftToRight();
        file.ToolTip = t.Place;
        body.Children.Add(file);
        if (t.IsSdltb) body.Children.Add(SdltbBox(t));
        if (t.IsCloud) body.Children.Add(CloudBox(t));

        if (s.Description.Length > 0)
            body.Children.Add(new TextBlock { Text = s.Description, Style = UiKit.Res<Style>("Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) }.OwnDirection());

        var stats = UiKit.Text(string.Format(CultureInfo.CurrentCulture, Strings.Tb_Stats, s.EntryCount, s.Languages.Count, s.Fields.Count), "Caption");
        stats.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(stats);

        body.Children.Add(ChipSection(Strings.Tb_Languages,
            s.Languages.Select(l => Chip(LanguageManager.Data($"{l.Index.Name} ({l.Index.Locale})"), string.Format(CultureInfo.CurrentCulture, Strings.Tb_Terms, l.Terms), LanguageFlag.For(l.Index.Locale)))));
        if (s.Fields.Count > 0)
            body.Children.Add(ChipSection(Strings.Tb_Fields, s.Fields.Select(f => Chip(LanguageManager.Data(f.Name), FieldTypeText(f)))));
        if (!t.Termbase.ReadOnly)
        {
            var definition = UiKit.Button("SecondaryButton", Strings.Def_Menu, (_, _) => _tools.EditDefinition(t), icon: "Edit");
            if (t.IsCloud)
            {
                // A cloud termbase's languages and fields are changed in Trados Cloud (TDD 13.3).
                definition.IsEnabled = false;
                ToolTipService.SetShowOnDisabled(definition, true);
                definition.ToolTip = Strings.Tb_CloudDefinition;
            }
            // Duplicates and compacting (#52); an .sdltb is written new and compact whenever it is saved.
            var duplicates = UiKit.Button("SecondaryButton", Strings.Dup_Menu, (_, _) => _tools.FindDuplicates(t), icon: "Copy");
            var compact = UiKit.Button("SecondaryButton", Strings.Cmp_Menu, (_, _) => _tools.Compact(t), icon: "Termbase");
            if (t.IsSdltb)
            {
                compact.IsEnabled = false;
                ToolTipService.SetShowOnDisabled(compact, true);
                compact.ToolTip = Strings.Cmp_Sdltb;
            }
            // Import and export (#81).
            var import = UiKit.Button("SecondaryButton", Strings.Imp_Menu, (_, _) => _tools.Import(t), icon: "ArrowDown");
            var export = UiKit.Button("SecondaryButton", Strings.Exp_Menu, (_, _) => _tools.Export(t), icon: "Upload");
            // A glossary document for a customer (#18).
            var glossary = UiKit.Button("SecondaryButton", Strings.Gls_Menu, (_, _) => _tools.Glossary(t), icon: "Layout", tooltip: Strings.Gls_MenuTip);
            // Update from a changed file (#15).
            var update = UiKit.Button("SecondaryButton", Strings.Upf_Menu, (_, _) => _tools.UpdateFromFile(t), icon: "Update");
            update.IsEnabled = !t.Termbase.ReadOnly;
            // Ready for AI translation (#62).
            var readiness = UiKit.Button("SecondaryButton", Strings.Rdy_Menu, (_, _) => _tools.CheckReadiness(t), icon: "Check", tooltip: Strings.Rdy_MenuTip);
            // Translation check (#63).
            var translation = UiKit.Button("SecondaryButton", Strings.Tc_Menu, (_, _) => _tools.CheckTranslation(t), icon: "Language", tooltip: Strings.Tc_MenuTip);
            // Change history (#20): kept in .ttb files only.
            var history = UiKit.Button("SecondaryButton", Strings.Hist_Menu, (_, _) => _tools.History(t), icon: "History", tooltip: Strings.Hist_MenuTip);
            var tools = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            foreach (var b in new[] { definition, duplicates, readiness, translation, compact, import, update, export, glossary, history })
            {
                if (b == history && !t.Termbase.RecordHistory) continue;
                b.Margin = new Thickness(0, 0, 8, 8);
                tools.Children.Add(b);
            }
            body.Children.Add(tools);
        }

        foreach (var warning in s.Warnings)
        {
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 10, 0, 0) };
            box.SetResourceReference(Border.BackgroundProperty, "WarningSoft");
            var text = new TextBlock { Text = LibraryText.Describe(warning), TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            box.Child = text;
            body.Children.Add(box);
        }
        // A named group, so a screen reader announces which termbase the details belong to.
        return new NamedGroup(s.Name) { Content = body };
    }

    /// <summary>
    /// For an .sdltb: that Vocabula works on a copy, whether it has changes not saved to a file, and the two ways to
    /// save it.
    /// </summary>
    private FrameworkElement SdltbBox(OpenTermbase t)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = Strings.Tb_SdltbNote, TextWrapping = TextWrapping.Wrap, Style = UiKit.Res<Style>("Body") });
        if (t.Unsaved)
        {
            var unsaved = new TextBlock { Text = Strings.Tb_SdltbUnsaved, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) };
            unsaved.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            panel.Children.Add(unsaved);
        }
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var ttb = UiKit.Button("PrimaryButton", Strings.Tb_SaveAsTtb, async (_, _) => await _actions.SaveAsTtb(t));
        var sdltb = UiKit.Button("SecondaryButton", Strings.Tb_SaveAsSdltb, async (_, _) => await _actions.SaveAsSdltb(t));
        ttb.Margin = new Thickness(0, 0, 8, 4);
        sdltb.Margin = new Thickness(0, 0, 0, 4);
        buttons.Children.Add(ttb);
        buttons.Children.Add(sdltb);
        panel.Children.Add(buttons);

        var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 6), Margin = new Thickness(0, 10, 0, 0), Child = panel };
        box.SetResourceReference(Border.BackgroundProperty, t.Unsaved ? "WarningSoft" : "BrandSoft");
        return box;
    }

    /// <summary>
    /// For a Trados Cloud termbase: that vocabula works on a copy, when it was read, whether it has changes not sent, and
    /// Save to Trados Cloud and Refresh (TDD 13.3).
    /// </summary>
    private FrameworkElement CloudBox(OpenTermbase t)
    {
        var cloud = t.Cloud!;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = Strings.Tb_CloudNote, TextWrapping = TextWrapping.Wrap, Style = UiKit.Res<Style>("Body") });
        panel.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudRead, cloud.State.ReadUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
            TextWrapping = TextWrapping.Wrap,
            Style = UiKit.Res<Style>("Caption"),
            Margin = new Thickness(0, 4, 0, 0),
        });
        if (t.Unsaved)
        {
            var unsaved = new TextBlock { Text = Strings.Tb_CloudUnsaved, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) };
            unsaved.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            panel.Children.Add(unsaved);
        }
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var busy = _actions.CloudBusy;
        var save = UiKit.Button("PrimaryButton", Strings.Tb_SaveToCloud, async (_, _) => await _actions.SaveToCloud(t), icon: "Upload");
        var refresh = UiKit.Button("SecondaryButton", Strings.Tb_RefreshFromCloud, async (_, _) => await _actions.RefreshFromCloud(t), icon: "Refresh");
        save.IsEnabled = refresh.IsEnabled = !busy && !t.Termbase.ReadOnly;
        save.Margin = new Thickness(0, 0, 8, 4);
        refresh.Margin = new Thickness(0, 0, 8, 4);
        buttons.Children.Add(save);
        buttons.Children.Add(refresh);
        if (busy)
        {
            var stop = UiKit.Button("GhostButton", Strings.Cl_Stop, (_, _) => _actions.StopCloud(), icon: "Stop");
            stop.Margin = new Thickness(0, 0, 0, 4);
            buttons.Children.Add(stop);
        }
        panel.Children.Add(buttons);
        var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 6), Margin = new Thickness(0, 10, 0, 0), Child = panel };
        box.SetResourceReference(Border.BackgroundProperty, t.Unsaved ? "WarningSoft" : "BrandSoft");
        return box;
    }

    private static FrameworkElement ChipSection(string label, IEnumerable<FrameworkElement> chips)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(UiKit.Text(label.ToUpper(CultureInfo.CurrentCulture), "SectionLabel"));
        var wrap = new WrapPanel();
        foreach (var c in chips) wrap.Children.Add(c);
        panel.Children.Add(wrap);
        return panel;
    }

    /// <param name="flag">Before the text: a language's flag (#54).</param>
    private static FrameworkElement Chip(string main, string detail, FrameworkElement? flag = null)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new System.Windows.Documents.Run(main) { FontWeight = FontWeights.SemiBold });
        var detailRun = new System.Windows.Documents.Run("  " + detail);
        detailRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
        text.Inlines.Add(detailRun);
        FrameworkElement content = text;
        if (flag is not null)
        {
            flag.Margin = new Thickness(0, 0, 6, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(flag);
            row.Children.Add(text);
            content = row;
        }
        var chip = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = content };
        chip.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        return chip;
    }

    private static string FieldTypeText(FieldDefinition f) => f.Type switch
    {
        FieldType.Picklist => string.Format(CultureInfo.CurrentCulture, Strings.FieldType_PicklistCount, f.Picklist.Count),
        FieldType.Number => Strings.FieldType_Number,
        FieldType.Date => Strings.FieldType_Date,
        FieldType.Boolean => Strings.FieldType_Boolean,
        FieldType.Multimedia => Strings.FieldType_Multimedia,
        _ => Strings.FieldType_Text,
    };
}
