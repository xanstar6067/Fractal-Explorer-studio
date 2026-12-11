using System.Windows.Automation.Peers;
using FractalExplorerWPF.Core.CoxeterMath;

namespace FractalExplorerWPF.Controls;

public partial class CoxeterSpiralEditor : System.Windows.Controls.UserControl
{
    internal int? Selected { get; private set; }

    public CoxeterSpiralEditor()
    {
        InitializeComponent();
        Load(null);
    }

    internal void Load(int? selected)
    {
        Selected = CoxeterSphereChain.NormalizeSelection(selected);
        SelectionHint.Text = Selected is int index
            ? $"Шар №{index} выделен золотым, восемь касающихся соседей — голубым. Щёлкните по фону, чтобы снять выделение."
            : "Щёлкните по шару, чтобы выделить восемь соседей. Перетащите цепочку, чтобы её повернуть.";
        UIElementAutomationPeer.FromElement(SelectionHint)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
