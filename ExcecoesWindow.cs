using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeradorEscalas.Models;

namespace GeradorEscalas;

/// <summary>
/// Janela "Fulano não pode atender:" com as opções escritas por extenso
/// ("Em nenhum domingo", "No 1º domingo do mês"...). Devolve as exceções marcadas em <see cref="Resultado"/>.
/// </summary>
public class ExcecoesWindow : Window
{
    public List<Excecao> Resultado { get; private set; } = new();

    readonly List<(CheckBox Caixa, Excecao Excecao)> opcoes = new();

    public ExcecoesWindow(Window dono, string nome, IEnumerable<DayOfWeek> dias, int semanaDoMes, List<Excecao> atuais)
    {
        Owner = dono;
        Title = $"Exceções — {nome}";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Background = (Brush)FindResource("Fundo");
        Foreground = (Brush)FindResource("Texto");

        var raiz = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        raiz.Children.Add(new TextBlock
        {
            Text = $"{nome} não pode atender:", FontSize = 17, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
        });
        raiz.Children.Add(new TextBlock
        {
            Text = "Marque só o que for exceção. Tudo desmarcado = pode em todos os dias do grupo.",
            Foreground = (Brush)FindResource("TextoSuave"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var cartao = new Border { Style = (Style)FindResource("CartaoBorda"), Padding = new Thickness(16, 12, 16, 8) };
        var lista = new StackPanel();
        var listaDias = dias.ToList();
        bool mensal = semanaDoMes > 0;

        foreach (var dia in listaDias)
        {
            bool fem = dia != DayOfWeek.Saturday && dia != DayOfWeek.Sunday;
            var nomeDia = Util.NomeDia(dia).ToLower(Util.Pt);

            if (listaDias.Count > 1)
                lista.Children.Add(new TextBlock
                {
                    Text = Util.NomeDia(dia), FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Primaria"), Margin = new Thickness(0, 4, 0, 6)
                });

            CheckBox Opcao(string texto, int semana)
            {
                var cb = new CheckBox
                {
                    Content = new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap },
                    IsChecked = atuais.Any(x => x.Dia == dia && x.Semana == semana),
                    Margin = new Thickness(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Center
                };
                opcoes.Add((cb, new Excecao { Dia = dia, Semana = semana }));
                lista.Children.Add(cb);
                return cb;
            }

            if (mensal)
            {
                // Evento mensal: só uma data por mês naquele dia.
                Opcao($"Não pode no {Util.DescricaoDia(dia, semanaDoMes).ToLower(Util.Pt)} (nenhuma vez)", 0);
                continue;
            }

            var nenhum = Opcao(fem ? $"Em nenhuma {nomeDia}" : $"Em nenhum {nomeDia}", 0);
            var especificas = new List<CheckBox>();
            for (int sem = 1; sem <= 5; sem++)
            {
                var ord = sem == 5 ? (fem ? "última" : "último") : (fem ? $"{sem}ª" : $"{sem}º");
                especificas.Add(Opcao($"{(fem ? "Na" : "No")} {ord} {nomeDia} do mês", sem));
            }

            // "Em nenhum" já inclui todas as semanas: desativa as específicas.
            void Ajustar()
            {
                bool todas = nenhum.IsChecked == true;
                foreach (var cb in especificas)
                {
                    cb.IsEnabled = !todas;
                    if (todas) cb.IsChecked = false;
                }
            }
            nenhum.Click += (_, _) => Ajustar();
            Ajustar();
        }

        if (listaDias.Count == 0)
            lista.Children.Add(new TextBlock { Text = "O grupo não tem dias definidos.", Foreground = Brushes.Gray });

        cartao.Child = lista;
        raiz.Children.Add(cartao);

        var botoes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var salvar = new Button { Content = "Salvar", Style = (Style)FindResource("BotaoPrimario"), IsDefault = true };
        salvar.Click += (_, _) =>
        {
            Resultado = opcoes.Where(o => o.Caixa.IsChecked == true).Select(o => o.Excecao).ToList();
            DialogResult = true;
        };
        var limpar = new Button { Content = "Sem exceções", Style = (Style)FindResource("BotaoSecundario"), ToolTip = "Desmarca tudo" };
        limpar.Click += (_, _) =>
        {
            foreach (var (cb, _) in opcoes) { cb.IsChecked = false; cb.IsEnabled = true; }
        };
        var cancelar = new Button { Content = "Cancelar", Style = (Style)FindResource("BotaoSecundario"), IsCancel = true };
        botoes.Children.Add(salvar);
        botoes.Children.Add(limpar);
        botoes.Children.Add(cancelar);
        raiz.Children.Add(botoes);

        Content = raiz;
    }
}
