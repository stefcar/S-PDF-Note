using System.Windows;
using SPdf.Core;

namespace SPdf.App.Views;

public partial class PasswordWindow : Window
{
    private readonly bool _confirm;

    public string Password => Pwd.Password;

    /// <summary>Password di un PDF protetto.</summary>
    public PasswordWindow(string fileName, bool wrongPassword)
        : this(L.T("Password richiesta"), fileName, wrongPassword, confirm: false, okText: L.T("Apri"))
    {
    }

    /// <summary>Finestra generica: con <paramref name="confirm"/> chiede la password due volte (nuova password).</summary>
    public PasswordWindow(string title, string subtitle, bool wrongPassword, bool confirm, string okText)
    {
        InitializeComponent();
        _confirm = confirm;
        Title = title;
        TitleText.Text = title;
        FileText.Text = subtitle;
        OkButton.Content = okText;
        WrongText.Visibility = wrongPassword ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPanel.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => Pwd.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_confirm)
        {
            if (Pwd.Password.Length < 6)
            {
                ShowProblem(L.T("La password deve avere almeno 6 caratteri."));
                return;
            }
            if (Pwd.Password != Pwd2.Password)
            {
                ShowProblem(L.T("Le due password non coincidono."));
                return;
            }
        }
        DialogResult = true;
    }

    private void ShowProblem(string text)
    {
        WrongText.Text = text;
        WrongText.Visibility = Visibility.Visible;
    }
}
