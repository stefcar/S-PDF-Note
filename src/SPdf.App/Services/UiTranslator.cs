using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using SPdf.Core;

namespace SPdf.App.Services;

/// <summary>
/// Traduce i testi scritti nelle finestre XAML (Text, Content, Header, ToolTip, Title) quando gli elementi
/// vengono caricati. I testi composti nel codice passano invece da L.T. In italiano non fa nulla.
/// </summary>
public static class UiTranslator
{
    public static void Register()
    {
        if (L.IsItalian) return;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => { if (s is DependencyObject d) TranslateTree(d); }), true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent,
            new ToolTipEventHandler((s, _) => { if (s is FrameworkElement fe) TranslateTip(fe); }), true);
    }

    /// <summary>Da chiamare subito dopo InitializeComponent: traduce anche le voci non ancora visibili.</summary>
    public static void TranslateWindow(DependencyObject root)
    {
        if (L.IsItalian) return;
        TranslateTree(root);
    }

    private static void TranslateTree(DependencyObject d)
    {
        Translate(d);
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject c) TranslateTree(c);
    }

    private static void Translate(DependencyObject d)
    {
        switch (d)
        {
            case Window w:
                Fix(w, Window.TitleProperty);
                break;
            case TextBlock tb:
                // testo composto da più parti ("di" + numero di pagine): si traduce ogni parte, non l'insieme
                var runs = LogicalTreeHelper.GetChildren(tb).OfType<Run>().ToList();
                if (runs.Count > 0)
                    foreach (var run in runs) Fix(run, Run.TextProperty);
                else
                    Fix(tb, TextBlock.TextProperty);
                break;
            case HeaderedItemsControl hi:
                Fix(hi, HeaderedItemsControl.HeaderProperty);
                break;
            case HeaderedContentControl hc:
                Fix(hc, HeaderedContentControl.HeaderProperty);
                Fix(hc, ContentControl.ContentProperty);
                break;
            case ContentControl cc:
                Fix(cc, ContentControl.ContentProperty);
                break;
        }
        if (d is FrameworkElement fe) TranslateTip(fe);
    }

    private static void TranslateTip(FrameworkElement fe)
    {
        Fix(fe, FrameworkElement.ToolTipProperty);
        if (fe.ToolTip is ToolTip { Content: string } tip) Fix(tip, ContentControl.ContentProperty);
    }

    /// <summary>Sostituisce un testo scritto nella finestra o nel modello; i valori collegati ai dati restano.</summary>
    private static bool Fix(DependencyObject d, DependencyProperty p)
    {
        var src = DependencyPropertyHelper.GetValueSource(d, p);
        if (src.IsExpression || src.IsAnimated || src.IsCoerced) return false;
        if (src.BaseValueSource is not (BaseValueSource.Local or BaseValueSource.ParentTemplate or BaseValueSource.Style)) return false;
        if (d.GetValue(p) is not string s || s.Length == 0 || BindingOperations.IsDataBound(d, p)) return false;
        var t = L.Translate(s, allowPrefix: false);
        if (!ReferenceEquals(t, s) && t != s) d.SetValue(p, t);
        return true;
    }
}
