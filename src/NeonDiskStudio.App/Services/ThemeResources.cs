using Avalonia;
using Avalonia.Controls;

namespace NeonDiskStudio.App.Services;

/// <summary>
/// Code-behind equivalent of <c>{DynamicResource key}</c>: the property follows
/// the resource, including theme-dictionary switches between Dark and Light.
/// </summary>
public static class ThemeResources
{
    public static T Themed<T>(this T control, AvaloniaProperty property, string key) where T : StyledElement
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }
}
