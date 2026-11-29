using System.Windows.Markup;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>
/// Перевод в XAML: Text="{l:T 'Русский', 'English'}". Апостроф внутри строки — \'.
/// При смене языка главное окно пересоздаётся, поэтому значения достаточно вычислить при загрузке.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T : MarkupExtension
{
    public string Ru { get; set; } = "";
    public string En { get; set; } = "";

    public T() { }

    public T(string ru, string en)
    {
        Ru = ru;
        En = en;
    }

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Ru, En);
}
