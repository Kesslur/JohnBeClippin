using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        ClipLibrary editorLibrary;
        Button previousClip, nextClip;

        void BuildNavigation(StackPanel root, StackPanel navigation, StackPanel heading, ClipLibrary library)
        {
            var stamp = Text(editing.DisplayTime(true),true);
            stamp.FontSize = 12;
            stamp.HorizontalAlignment = HorizontalAlignment.Center;
            stamp.ToolTip = editing.Folder;
            root.RegisterName("EditorStamp",stamp);
            heading.Children.Add(stamp);
            previousClip = NavigationButton(root,navigation,false);
            nextClip = NavigationButton(root,navigation,true);
            if (library == null)
            {
                try { library = new ClipLibrary(settings.Folder); }
                catch (IOException e) { Toast(e.Message); }
                catch (UnauthorizedAccessException e) { Toast(e.Message); }
            }
            UpdateNavigation(library);
        }

        Button NavigationButton(StackPanel root, StackPanel group, bool older)
        {
            var clip = editing;
            var button = Button(older ? "Next ›" : "‹ Previous",() => Navigate(clip,older));
            string id = older ? "EditorNext" : "EditorPrevious";
            root.RegisterName(id,button);
            AutomationProperties.SetAutomationId(button,id);
            AutomationProperties.SetName(button,older ? "Next clip" : "Previous clip");
            button.ToolTip = older ? "Next clip (older)" : "Previous clip (newer)";
            button.Background = Color("Subtle");
            button.FontSize = 13;
            button.Padding = new Thickness(6,3,6,3);
            button.MinHeight = 29;
            button.Margin = new Thickness(5,0,0,0);
            group.Children.Add(button);
            return button;
        }

        void UpdateNavigation(ClipLibrary library)
        {
            editorLibrary = library;
            previousClip.IsEnabled = library != null && library.Adjacent(editing,false) != null;
            nextClip.IsEnabled = library != null && library.Adjacent(editing,true) != null;
        }

        void Navigate(Clip from, bool older)
        {
            if (editing != from || editorLibrary == null || !CanOpenClip()) return;
            // A recording can disappear between drawing its button and clicking it.
            var target = editorLibrary.Adjacent(from,older);
            if (target == null) { Reload(); return; }
            Edit(target,editorLibrary);
        }

        void AdvanceAfterDelete()
        {
            var target = editorLibrary == null ? null :
                editorLibrary.Adjacent(editing,true) ?? editorLibrary.Adjacent(editing,false);
            if (target == null) Home();
            else Edit(target,editorLibrary);
        }
    }
}
