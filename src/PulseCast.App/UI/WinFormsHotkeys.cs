using System.Windows.Forms;

namespace PulseCast.App.UI;

/// <summary>WinForms side of the Advanced hotkeys. <c>HotkeyKey</c> values match <see cref="Keys"/>.</summary>
internal static class WinFormsHotkeys
{
    public static bool IsTypingTarget(Control? control)
    {
        while (control is not null)
        {
            if (control is TextBoxBase or NumericUpDown)
            {
                return true;
            }

            if (control is ComboBox combo && combo.DropDownStyle != ComboBoxStyle.DropDownList)
            {
                return true;
            }

            control = control.Parent;
        }

        return false;
    }
}
