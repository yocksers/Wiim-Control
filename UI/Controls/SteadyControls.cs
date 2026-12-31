using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace WiimControl;

class SteadyComboBox : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (IsDropDownOpen) base.OnPointerWheelChanged(e);
    }
}

sealed class SteadyNumericUpDown : NumericUpDown
{
    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        e.NameScope.Find<Spinner>("PART_Spinner")?.AddHandler(PointerWheelChangedEvent, (_, wheel) => wheel.Handled = false, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnSpin(SpinEventArgs e)
    {
        if (!e.UsingMouseWheel) base.OnSpin(e);
    }
}
