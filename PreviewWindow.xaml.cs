using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GeradorEscalas.Models;
using GeradorEscalas.Services;
using Microsoft.Win32;

namespace GeradorEscalas;

public partial class PreviewWindow : Window
{
    record Opcao(Colaborador? Pessoa, string Texto);

    class CelulaEdicao
    {
        public Border Borda = null!;
        public ComboBox Combo = null!;
        public Posto Posto = null!;
        public DiaEscala Dia = null!;
    }

    static readonly Brush CorEditado = new SolidColorBrush(Color.FromRgb(255, 240, 170));
    static readonly Brush CorConflito = new SolidColorBrush(Color.FromRgb(255, 190, 170));
    static readonly Brush Zebra = new SolidColorBrush(Color.FromRgb(246, 247, 249));

    readonly Dados dados;
    readonly ResultadoRodizio res;
    readonly List<Opcao> opcoes;
    readonly Dictionary<Posto, Colaborador?> original = new();
    readonly List<CelulaEdicao> celulas = new();

    public PreviewWindow(Window dono, Dados dados, ResultadoRodizio res)
    {
        InitializeComponent();
        Owner = dono;
        this.dados = dados;
        this.res = res;

        // Nomes repetidos no cadastro ganham o telefone ao lado para não confundir.
        var repetidos = dados.Colaboradores.GroupBy(c => c.Nome.Trim().ToLower())
                             .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        opcoes = new List<Opcao> { new(null, "—") };
        opcoes.AddRange(dados.Colaboradores
            .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new Opcao(c, repetidos.Contains(c.Nome.Trim().ToLower())
                ? $"{c.Nome} ({c.Telefone})" : c.Nome)));

        txtTitulo.Text = $"{res.Rodizio.Nome} • {res.Inicio:dd/MM/yyyy} a {res.Fim:dd/MM/yyyy}";
        txtAvisos.Text = string.Join("\n", res.Avisos);
        bdAvisos.Visibility = res.Avisos.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        foreach (var bloco in res.Blocos)
            tabs.Items.Add(new TabItem { Header = DescricaoBloco(bloco), Content = ConstruirBloco(bloco) });

        if (res.Blocos.Count == 0)
            txtStatus.Text = "Nenhum evento encontrado para os grupos desta escala.";

        Realcar();
    }

    static string DescricaoBloco(BlocoServico b) =>
        $"{b.Servico.Nome} — {b.DescricaoDias} {b.Servico.Horario:hh\\:mm}";

    UIElement ConstruirBloco(BlocoServico bloco)
    {
        var grid = new Grid { Margin = new Thickness(6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var _ in res.Locais)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 170 });

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Cabecalho(grid, 0, 0, "Data");
        Cabecalho(grid, 0, 1, "Grupo");
        for (int j = 0; j < res.Locais.Count; j++) Cabecalho(grid, 0, j + 2, res.Locais[j]);

        for (int i = 0; i < bloco.Dias.Count; i++)
        {
            var dia = bloco.Dias[i];
            int linha = i + 1;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (i % 2 == 1)
            {
                // Linhas alternadas (zebra) para facilitar a leitura.
                var fundo = new Border { Background = Zebra, CornerRadius = new CornerRadius(4) };
                Grid.SetRow(fundo, linha); Grid.SetColumnSpan(fundo, res.Locais.Count + 2);
                grid.Children.Add(fundo);
            }

            var data = new TextBlock
            {
                Text = dia.Data.ToString("ddd dd/MM/yyyy", Util.Pt),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(6, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(data, linha); Grid.SetColumn(data, 0); grid.Children.Add(data);

            var grupo = new TextBlock
            {
                Text = dia.Grupo.Nome,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(grupo, linha); Grid.SetColumn(grupo, 1); grid.Children.Add(grupo);

            for (int j = 0; j < dia.Postos.Count; j++)
            {
                var posto = dia.Postos[j];
                original[posto] = posto.Pessoa;

                var combo = new ComboBox
                {
                    ItemsSource = opcoes,
                    DisplayMemberPath = "Texto",
                    SelectedItem = OpcaoDe(posto.Pessoa),
                    Margin = new Thickness(1)
                };
                var borda = new Border { Child = combo, Padding = new Thickness(2), Margin = new Thickness(1) };
                var celula = new CelulaEdicao { Borda = borda, Combo = combo, Posto = posto, Dia = dia };
                celulas.Add(celula);

                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is Opcao o) posto.Pessoa = o.Pessoa;
                    Realcar();
                };

                Grid.SetRow(borda, linha); Grid.SetColumn(borda, j + 2); grid.Children.Add(borda);
            }
        }

        return new ScrollViewer
        {
            Content = grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    static void Cabecalho(Grid grid, int linha, int coluna, string texto)
    {
        var b = new Border
        {
            Background = (Brush)Application.Current.FindResource("Primaria"),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = new TextBlock { Text = texto, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold }
        };
        Grid.SetRow(b, linha); Grid.SetColumn(b, coluna); grid.Children.Add(b);
    }

    Opcao OpcaoDe(Colaborador? pessoa) =>
        opcoes.FirstOrDefault(o => o.Pessoa?.Id == pessoa?.Id) ?? opcoes[0];

    /// <summary>Destaca células alteradas (amarelo) e pessoa repetida no mesmo dia (vermelho).</summary>
    void Realcar()
    {
        int alteradas = 0, conflitos = 0;
        foreach (var c in celulas)
        {
            bool editado = c.Posto.Pessoa?.Id != original[c.Posto]?.Id;
            bool conflito = c.Posto.Pessoa != null &&
                            c.Dia.Postos.Count(p => p.Pessoa?.Id == c.Posto.Pessoa.Id) > 1;
            if (editado) alteradas++;
            if (conflito) conflitos++;
            c.Borda.Background = conflito ? CorConflito : editado ? CorEditado : Brushes.Transparent;
        }

        var texto = alteradas == 0 ? "Nenhuma alteração manual"
            : alteradas == 1 ? "1 alteração manual" : $"{alteradas} alterações manuais";
        if (conflitos > 0) texto += $"  •  {conflitos} célula(s) em conflito";
        txtStatus.Text = texto;
    }

    void Restaurar_Click(object sender, RoutedEventArgs e)
    {
        if (celulas.All(c => c.Posto.Pessoa?.Id == original[c.Posto]?.Id)) return;
        if (MessageBox.Show("Desfazer todas as alterações manuais?", "Confirmar",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        foreach (var c in celulas)
        {
            c.Posto.Pessoa = original[c.Posto];
            c.Combo.SelectedItem = OpcaoDe(c.Posto.Pessoa);
        }
        Realcar();
    }

    void Fechar_Click(object sender, RoutedEventArgs e) => Close();

    void GerarPdf_Click(object sender, RoutedEventArgs e)
    {
        string caminho;
        try { caminho = ArquivoPdf.Salvar(res, dados.Config); }
        catch (Exception ex)
        {
            MessageBox.Show("Não foi possível gerar o PDF.\n\n" + ex.Message, "Atenção",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Guarda na escala o período do último PDF gerado.
        res.Rodizio.UltimoPdfInicio = res.Inicio;
        res.Rodizio.UltimoPdfFim = res.Fim;
        try { DataStore.Salvar(dados); } catch { /* não impede o PDF */ }

        txtPdf.Text = "✓ PDF salvo em " + caminho;
        txtPdf.ToolTip = caminho;
        ArquivoPdf.Abrir(caminho);
    }
}
