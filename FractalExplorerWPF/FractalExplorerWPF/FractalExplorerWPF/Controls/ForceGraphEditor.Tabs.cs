using System.Windows;
using System.Windows.Controls;

namespace FractalExplorerWPF.Controls;

/// <summary>Вкладки панели: Граф, Укладка, Выбор, Вид. Все разделы остаются в дереве элементов — меняется только видимость.</summary>
public partial class ForceGraphEditor
{
    public const int TabCount=4;
    private static int _lastTab;
    /// <summary>Номер показанной вкладки: 0 — Граф, 1 — Укладка, 2 — Выбор, 3 — Вид.</summary>
    public int ActiveTab { get; private set; }

    private void InitializeTabs() => ShowTab(_lastTab);
    public void ShowTab(int tab)
    {
        tab=Math.Clamp(tab,0,TabCount-1); ActiveTab=_lastTab=tab;
        if(TabGraphPanel is null || TabViewPanel is null) return;
        Panel[] panels=[TabGraphPanel,TabLayoutPanel,TabSelectPanel,TabViewPanel];
        RadioButton[] buttons=[TabGraphButton,TabLayoutButton,TabSelectButton,TabViewButton];
        for(int i=0;i<TabCount;i++)
        {
            panels[i].Visibility=i==tab ? Visibility.Visible : Visibility.Collapsed;
            if(buttons[i].IsChecked!=(i==tab)) buttons[i].IsChecked=i==tab;
        }
    }
    private void TabChecked(object sender,RoutedEventArgs e)
    {
        if(TabViewButton is null) return;
        RadioButton[] buttons=[TabGraphButton,TabLayoutButton,TabSelectButton,TabViewButton];
        int index=Array.IndexOf(buttons,sender); if(index>=0) ShowTab(index);
    }
}
