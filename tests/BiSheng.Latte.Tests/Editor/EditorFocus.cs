using System.Windows.Input;
using ICSharpCode.AvalonEdit;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>离屏控件没有活动窗口。通过 WPF 路由事件模拟正文焦点切换，不抢占用户的键盘焦点。</summary>
internal static class EditorFocus
{
    /// <summary>模拟正文获得或失去键盘焦点，保留当前光标位置。</summary>
    internal static void SetTextFocus(this TextEditor editor, bool focused)
    {
        var area = editor.TextArea;
        area.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0,
            focused ? null : area, focused ? area : null)
        {
            RoutedEvent = focused ? Keyboard.GotKeyboardFocusEvent : Keyboard.LostKeyboardFocusEvent
        });
    }
}
