using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.SqlClient;

namespace Obuv;

// Загрузка изображений, подстановка заглушки и подготовка фото к сохранению.
internal static class Assets
{
    public static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "assets");

    public static string Resolve(string relative) => Path.GetFullPath(relative, AppContext.BaseDirectory);

    public static BitmapSource Picture(string? relative)
    {
        if (!string.IsNullOrEmpty(relative))
        {
            try { return Load(Resolve(relative)); }
            catch (Exception e) when (e is IOException or ArgumentException or FormatException or NotSupportedException or UnauthorizedAccessException) { }
        }
        return Load(Path.Combine(Folder, "picture.png"));
    }

    public static BitmapSource Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        BitmapFrame image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        image.Freeze();
        return image;
    }

    public static BitmapSource Limit(BitmapSource source)
    {
        double scale = Math.Min(1, Math.Min(300.0 / source.PixelWidth, 200.0 / source.PixelHeight));
        if (scale == 1)
            return source;
        var image = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        image.Freeze();
        return image;
    }

    public static void SavePng(BitmapSource picture, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }
}

// Общие проверки полей, форматирование и диалоги приложения.
internal static class Ui
{
    public static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static void Guard(Action action)
    {
        try { action(); }
        catch (InvalidOperationException e) { Error(e.Message); }
        catch (SqlException) { Error("Операцию с базой выполнить не удалось. Проверьте подключение к Obuv в LocalDB и повторите действие."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error("Не удалось прочитать или сохранить файл. Проверьте путь и права доступа, затем повторите действие.");
        }
    }

    public static string Required(TextBox field, string name, int maximum)
    {
        string value = field.Text.Trim();
        if (value.Length > 0 && value.Length <= maximum)
            return value;
        field.Focus();
        throw new InvalidOperationException($"Заполните поле «{name}». Допустимо до {maximum} символов.");
    }

    public static int ChoiceId(ComboBox input) => input.SelectedValue is int id
        ? id : throw new InvalidOperationException("Выберите значение из списка.");

    public static void Select(ComboBox input, List<Choice> choices, int? id = null)
    {
        input.ItemsSource = choices;
        if (id is null)
            input.SelectedIndex = 0;
        else
            input.SelectedValue = id;
    }

    public static string Money(decimal amount) => amount.ToString("N2", Russian) + " ₽";

    public static string DateText(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "—";

    public static void Error(string text, string title = "Ошибка") =>
        Message(text, title, MessageBoxImage.Error, MessageBoxButton.OK, MessageBoxResult.OK);

    public static void Info(string text, string title = "Информация") =>
        Message(text, title, MessageBoxImage.Information, MessageBoxButton.OK, MessageBoxResult.OK);

    public static bool Confirm(string text) => Message(text, "Подтверждение удаления",
        MessageBoxImage.Warning, MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes;

    private static MessageBoxResult Message(string text, string title, MessageBoxImage icon, MessageBoxButton buttons, MessageBoxResult choice)
    {
        Window? owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        return owner is null ? MessageBox.Show(text, title, buttons, icon, choice)
            : MessageBox.Show(owner, text, title, buttons, icon, choice);
    }
}
