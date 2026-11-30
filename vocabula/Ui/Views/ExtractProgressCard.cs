using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Extract workspace's progress card (#28, TDD 4.5), at the foot of the Sources panel: the steps of the operation
/// under way or done last (<see cref="RunProgress"/>), each with a mark and where it stands, a bar under the step under
/// way (without a percentage until a model step knows its requests), and below them the time taken, the model's tokens
/// and the cost at the prices set.  With no price set for a hosted model the cost line says so and leads to Settings ›
/// Assistant; a model on this computer costs nothing.  The card stays after the operation as a summary until the next.
/// </summary>
public sealed class ExtractProgressCard : Border
{
    private readonly ExtractWorkspace _workspace;
    private readonly Action<string> _openSettings;
    private readonly TextBlock _heading = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly StackPanel _steps = new();
    private readonly Grid _totals = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _time = Value(), _tokens = Value(), _cost = Value(), _projection = Value();
    private readonly TextBlock _tokensLabel, _costLabel;
    private readonly StackPanel _noPrice = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _noPriceText = Value();
    private readonly TextBlock _note = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public ExtractProgressCard(ExtractWorkspace workspace, Action<string> openSettings)
    {
        _workspace = workspace;
        _openSettings = openSettings;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(12, 10, 12, 10);
        Margin = new Thickness(0, 10, 0, 0);
        this.Themed(BorderBrushProperty, "Border");
        Visibility = Visibility.Collapsed;

        // The heading says the step under way, or how the operation ended, and is announced as it changes.
        _heading.Themed(TextBlock.ForegroundProperty, "Ink");
        AutomationProperties.SetLiveSetting(_heading, AutomationLiveSetting.Polite);

        _totals.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _totals.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Row(0, Label(Strings.Ex_CardTime), _time);
        _tokensLabel = Label(Strings.Ex_CardTokens);
        Row(1, _tokensLabel, _tokens);
        _costLabel = Label(Strings.Ex_CardCost);
        var setPrices = UiKit.Button("GhostButton", Strings.Cost_SetPrices, (_, _) => _openSettings("Assistant"));
        setPrices.Padding = new Thickness(6, 0, 6, 0);
        setPrices.Margin = new Thickness(6, -2, 0, 0);
        setPrices.VerticalAlignment = VerticalAlignment.Top;
        _noPrice.Children.Add(_noPriceText);
        _noPrice.Children.Add(setPrices);
        // At this rate (#48): the cost the operation is heading for, when it is well over the estimate or the limit.
        _projection.Themed(TextBlock.ForegroundProperty, "Warning");
        AutomationProperties.SetLiveSetting(_projection, AutomationLiveSetting.Polite);
        var cost = new StackPanel { Children = { _cost, _projection, _noPrice } };
        Row(2, _costLabel, cost);
        _note.Text = Strings.Cost_Note;
        _note.Themed(TextBlock.ForegroundProperty, "Muted");

        Child = new StackPanel { Children = { _heading, _steps, _totals, _note } };
        _clock.Tick += (_, _) => ShowTime();
    }

    private static TextBlock Value() => new TextBlock { TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");

    private static TextBlock Label(string text) =>
        new TextBlock { Text = text, Margin = new Thickness(0, 0, 12, 3) }.Themed(TextBlock.ForegroundProperty, "Muted");

    private void Row(int row, FrameworkElement label, FrameworkElement value)
    {
        _totals.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(label, row);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        value.Margin = new Thickness(0, 0, 0, 3);
        _totals.Children.Add(label);
        _totals.Children.Add(value);
    }

    private RunProgress Progress => _workspace.Progress;

    /// <summary>The card drawn again from the progress: the steps, the time, the tokens and the cost.</summary>
    public void Refresh()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(Refresh);
            return;
        }
        Visibility = Progress.Started ? Visibility.Visible : Visibility.Collapsed;
        if (!Progress.Started) return;
        if (Progress.Running && !_clock.IsEnabled) _clock.Start();
        if (!Progress.Running) _clock.Stop();

        _heading.Text = Progress.Running
            ? Progress.Current is { } now ? ExtractionTexts.StageName(now.Stage) : Strings.Ex_CardTitle
            : Progress.Steps.Any(s => s.State == StepState.Stopped) ? Strings.Ex_StepStopped : Strings.Ex_CardFinished;

        _steps.Children.Clear();
        foreach (var step in Progress.Steps) _steps.Children.Add(StepRow(step));

        ShowTime();
        ShowCost();
    }

    /// <summary>A step: its mark, its name and where it stands; the step under way has a bar under it.</summary>
    private FrameworkElement StepRow(RunStep step)
    {
        var name = ExtractionTexts.StageName(step.Stage);
        var state = step.State switch
        {
            StepState.Done => Strings.Ex_StepDone,
            StepState.Stopped => Strings.Ex_StepStopped,
            StepState.Skipped => Strings.Ex_StepSkipped,
            StepState.UnderWay when step.Total > 0 => string.Format(CultureInfo.CurrentCulture, Strings.Ex_StepCount, step.Done, step.Total),
            _ => "",
        };
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mark = Mark(step.State);
        grid.Children.Add(mark);
        var text = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
            .Themed(TextBlock.ForegroundProperty, step.State is StepState.Waiting or StepState.Skipped ? "Muted" : "Ink");
        if (step.State == StepState.UnderWay) text.FontWeight = FontWeights.SemiBold;
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var where = new TextBlock { Text = state, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Muted");
        Grid.SetColumn(where, 2);
        grid.Children.Add(where);
        AutomationProperties.SetName(grid, state.Length > 0 ? $"{name}, {state}" : name);
        if (step.State != StepState.UnderWay) return grid;

        // Requests done of all for a model step; moving without a percentage while reading and finding.
        var bar = new ProgressBar { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(24, 4, 0, 2) };
        if (step.Total > 0) bar.Value = (double)step.Done / step.Total;
        else bar.IsIndeterminate = true;
        AutomationProperties.SetName(bar, name);
        return new StackPanel { Children = { grid, bar } };
    }

    /// <summary>A step's mark: a ring while waiting, a filled dot under way, a tick when done, Stop when stopped, a dash when skipped.</summary>
    private static FrameworkElement Mark(StepState state)
    {
        FrameworkElement mark = state switch
        {
            StepState.Done => Coloured(UiKit.Icon("Check", 14), "Brand"),
            StepState.Stopped => Coloured(UiKit.Icon("Stop", 13), "Warning"),
            StepState.Skipped => new Rectangle { Width = 9, Height = 1.6 }.Themed(Shape.FillProperty, "Muted"),
            StepState.UnderWay => new Ellipse { Width = 10, Height = 10 }.Themed(Shape.FillProperty, "Brand"),
            _ => new Ellipse { Width = 10, Height = 10, StrokeThickness = 1.4 }.Themed(Shape.StrokeProperty, "Muted"),
        };
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.VerticalAlignment = VerticalAlignment.Center;
        mark.Margin = new Thickness(2, 0, 0, 0);
        return mark;
    }

    private static Path Coloured(Path icon, string key)
    {
        icon.SetResourceReference(Shape.StrokeProperty, key);
        return icon;
    }

    private void ShowTime()
    {
        var elapsed = Progress.Elapsed(DateTime.UtcNow);
        _time.Text = elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// The model's tokens and the cost, shown when the operation has a model step: the cost so far (against the estimate
    /// when it had one), nothing for a model on this computer, or that the model has no price, with Set prices.
    /// </summary>
    /// <summary>
    /// While the operation runs, the cost at the rate seen so far, when it goes past the spending limit (which stops the
    /// AI model there) or is well over the estimate (#48).
    /// </summary>
    private void ShowProjection(AssistantSettings settings)
    {
        if (!Progress.Running || Progress.ProjectedCost is not { } projected) return;
        var amount = TokenCost.Amount(projected, settings.Currency);
        if (settings.ExtractionLimit is { } limit && projected > limit)
            _projection.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_CardProjectedLimit, amount, TokenCost.Amount(limit, settings.Currency));
        else if (Progress.OverEstimate)
            _projection.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_CardProjected, amount);
        else return;
        _projection.Visibility = Visibility.Visible;
    }

    private void ShowCost()
    {
        var settings = _workspace.Settings.Assistant;
        var model = Progress.Steps.Any(s => s.Stage is RunStage.ModelCandidates or RunStage.ModelTargets or RunStage.ModelBaseForms or RunStage.Definitions);
        foreach (var e in new FrameworkElement[] { _tokensLabel, _tokens, _costLabel, (FrameworkElement)_cost.Parent })
            e.Visibility = model ? Visibility.Visible : Visibility.Collapsed;
        _note.Visibility = Visibility.Collapsed;
        _noPrice.Visibility = Visibility.Collapsed;
        _projection.Visibility = Visibility.Collapsed;
        _cost.Visibility = Visibility.Visible;
        if (!model) return;

        var usage = Progress.Usage;
        _tokens.Text = string.Format(CultureInfo.CurrentCulture, Strings.Cost_Tokens, usage.AllInput, usage.Output);
        if (settings.IsLocal)
        {
            _cost.Text = Strings.Cost_Local;
            return;
        }
        if (Progress.Cost is { } cost && settings.Price is not null)
        {
            var amount = TokenCost.Amount(cost, settings.Currency);
            _cost.Text = Progress.EstimatedCost is { } estimate
                ? string.Format(CultureInfo.CurrentCulture, Strings.Ex_CardCostOf, amount, TokenCost.Amount(estimate, settings.Currency))
                : string.Format(CultureInfo.CurrentCulture, Strings.Ex_CardCostAbout, amount);
            _note.Visibility = Visibility.Visible;
            ShowProjection(settings);
            return;
        }
        // A hosted model with no price: say so, and where to set one.
        _cost.Visibility = Visibility.Collapsed;
        _noPriceText.Text = string.Format(CultureInfo.CurrentCulture, Strings.Cost_NoPrice, LanguageManager.Data(settings.Model));
        _noPrice.Visibility = Visibility.Visible;
    }
}
