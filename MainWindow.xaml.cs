using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GeradorEscalas.Models;
using GeradorEscalas.Services;
using Microsoft.Win32;

namespace GeradorEscalas;

public class Selecionavel<T> : System.ComponentModel.INotifyPropertyChanged
{
    bool selecionado;
    public T Item { get; set; } = default!;
    public string Texto { get; set; } = "";
    public bool Selecionado
    {
        get => selecionado;
        set
        {
            if (selecionado == value) return;
            selecionado = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Selecionado)));
        }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public record SemanaItem(int Valor, string Nome);

/// <summary>Uma tela de cadastro: sabe tirar um "retrato" do que está na tela e salvar.</summary>
public sealed class Formulario
{
    readonly Func<string> estado;
    string foto = "";

    public Formulario(string descricao, Func<string> estado, Func<bool> salvar)
    {
        Descricao = descricao;
        this.estado = estado;
        Salvar = salvar;
    }

    public string Descricao { get; }
    public Func<bool> Salvar { get; }
    public bool Alterado => estado() != foto;
    public void MarcarSalvo() => foto = estado();
}

/// <summary>Opção do combo de cargo do grupo (Id nulo = qualquer cargo).</summary>
public record OpcaoCargo(Guid? Id, string Nome);

/// <summary>Colaborador na lista "No grupo", com as suas exceções.</summary>
public class MembroEdicao
{
    public MembroEdicao(Colaborador colab, List<Excecao> excecoes) { Colab = colab; Excecoes = excecoes; }

    public Colaborador Colab { get; }
    public List<Excecao> Excecoes { get; set; }
    public string Nome => Colab.Nome;
    public string Detalhe => Colab.Detalhe;
    public string TextoExcecoes => Excecoes.Count == 0 ? ""
        : "Não pode: " + string.Join(", ", Excecoes.OrderBy(x => ((int)x.Dia + 6) % 7).ThenBy(x => x.Semana).Select(x => x.Descricao));
    public Visibility VisibilidadeExcecoes => Excecoes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window
{

    readonly Dados dados;

    Colaborador? colabAtual;
    Cargo? cargoAtual;
    int paginaCargo;
    const int ItensPorPagina = 20;
    Servico? servAtual;
    Grupo? grupoAtual;
    Rodizio? rodAtual;

    List<Selecionavel<Grupo>> opcoesGrupo = new();
    readonly ObservableCollection<string> locaisEdicao = new();
    readonly List<string> minutos = Enumerable.Range(0, 12).Select(i => (i * 5).ToString("00")).ToList();

    // Controle de alterações não salvas (um por tela de cadastro).
    readonly Formulario fCargo, fColab, fServ, fGrupo, fRod, fConfig;
    bool ignorarNavegacao;
    TabItem? abaAtual;

    readonly DispatcherTimer timerToast = new() { Interval = TimeSpan.FromSeconds(2.5) };
    bool carregando;
    bool carregandoPdf;

    public MainWindow()
    {
        InitializeComponent();

        dados = DataStore.Carregar();

        fCargo = new Formulario("o cargo", () => txtCargoNome.Text.Trim(), SalvarCargo);
        fColab = new Formulario("o colaborador", EstadoColab, SalvarColab);
        fServ = new Formulario("o evento", EstadoServ, SalvarServ);
        fGrupo = new Formulario("o grupo", EstadoGrupo, SalvarGrupo);
        fRod = new Formulario("a escala", EstadoRod, SalvarRod);
        fConfig = new Formulario("as configurações", () => txtIgreja.Text.Trim(), SalvarConfig);
        Closing += (_, e) => { if (!PodeSair(FormularioDaAba(tabs.SelectedItem))) e.Cancel = true; };

        Vincular(lbColab, dados.Colaboradores);
        // Colaboradores separados por cargo (quem tem mais de um cargo fica na seção com a combinação deles).
        var visaoColab = CollectionViewSource.GetDefaultView(dados.Colaboradores);
        visaoColab.SortDescriptions.Clear();
        visaoColab.SortDescriptions.Add(new SortDescription(nameof(Colaborador.OrdemCargo), ListSortDirection.Ascending));
        visaoColab.SortDescriptions.Add(new SortDescription(nameof(Colaborador.Nome), ListSortDirection.Ascending));
        visaoColab.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Colaborador.GrupoCargo)));
        Vincular(lbCargo, dados.Cargos);
        Vincular(lbServ, dados.Servicos);
        Vincular(lbGrupo, dados.Grupos);
        // Lista de grupos separada por evento (seções em ordem alfabética do evento).
        // Dentro de cada evento: ordem dos dias da semana, depois cargo, depois a letra (A, B...).
        var visaoGrupos = CollectionViewSource.GetDefaultView(dados.Grupos);
        visaoGrupos.SortDescriptions.Clear();
        visaoGrupos.SortDescriptions.Add(new SortDescription(nameof(Grupo.NomeServico), ListSortDirection.Ascending));
        visaoGrupos.SortDescriptions.Add(new SortDescription(nameof(Grupo.Ordem), ListSortDirection.Ascending));
        visaoGrupos.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Grupo.NomeServico)));
        visaoGrupos.Filter = FiltroGrupo;
        Vincular(lbRod, dados.Rodizios);
        // Escalas na ordem dos dias da semana (depois pelo nome).
        var visaoRod = CollectionViewSource.GetDefaultView(dados.Rodizios);
        visaoRod.SortDescriptions.Clear();
        visaoRod.SortDescriptions.Add(new SortDescription(nameof(Rodizio.Ordem), ListSortDirection.Ascending));
        visaoRod.SortDescriptions.Add(new SortDescription(nameof(Rodizio.Nome), ListSortDirection.Ascending));
        CollectionViewSource.GetDefaultView(dados.Colaboradores).Filter = FiltroColab;

        // O combo de evento compartilha a coleção (e a ordenação) da lista de eventos.
        cbGrupoServico.ItemsSource = dados.Servicos;

        cbServSemana.ItemsSource = Util.Semanas.Select(s => new SemanaItem(s.Valor, s.Nome)).ToList();
        cbServHora.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        cbServMin.ItemsSource = minutos;
        lbLocais.ItemsSource = locaisEdicao;
        lbMembros.ItemsSource = membrosEdicao;
        cbFonteEscala.ItemsSource = Enumerable.Range(8, 17).Select(i => (float)i).ToList();   // 8 a 24 pt
        cbFonteNomes.ItemsSource = Enumerable.Range(8, 13).Select(i => (float)i).ToList();    // 8 a 20 pt
        cbFonteTel.ItemsSource = Enumerable.Range(8, 15).Select(i => (float)i).ToList();      // 8 a 22 pt

        // Versão no rodapé do menu.
        var versao = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        tabs.Tag = versao == null ? "" : $"Versão {versao.Major}.{versao.Minor}.{versao.Build}";

        timerToast.Tick += (_, _) => { timerToast.Stop(); bdToast.Visibility = Visibility.Collapsed; };

        dpRodInicio.SelectedDate = DateTime.Today;
        AplicarPeriodo();   // período padrão (anual): 1º de janeiro do próximo ano

        AtualizarResumos();
        CarregarConfig();
        CarregarColab();
        CarregarCargo();
        CarregarServ();
        CarregarGrupo();
        rodAtual = lbRod.Items.Count > 0 ? lbRod.Items[0] as Rodizio : null;   // primeira da lista
        Reselecionar(lbRod, rodAtual);   // já abre o primeiro rodízio, pronto para gerar
        CarregarRod();

        abaAtual = tabs.SelectedItem as TabItem;
        AtualizarInicio();
        Loaded += (_, _) =>
        {
            if (DataStore.AvisoInicial is string aviso)
                MessageBox.Show(this, aviso, "Dados restaurados", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
    }

    // ───────────────────────── utilitários ─────────────────────────

    static void Vincular<T>(ListBox lb, ObservableCollection<T> fonte)
    {
        lb.ItemsSource = fonte;
        var view = CollectionViewSource.GetDefaultView(fonte);
        view.SortDescriptions.Add(new SortDescription("Nome", ListSortDirection.Ascending));
    }

    static void Atualizar<T>(ObservableCollection<T> fonte) =>
        CollectionViewSource.GetDefaultView(fonte).Refresh();

    bool Persistir()
    {
        try { DataStore.Salvar(dados); return true; }
        catch (Exception ex) { Erro("Não foi possível salvar os dados: " + ex.Message); return false; }
    }

    /// <summary>Mensagem curta de confirmação no canto da tela, que some sozinha.</summary>
    void Avisar(string msg) => MostrarToast(msg, orientacao: false);

    /// <summary>Orientação do que ajustar (âmbar, fica mais tempo), usada pelo "Corrigir" da verificação.</summary>
    void Orientar(string msg) => MostrarToast(msg, orientacao: true);

    void MostrarToast(string msg, bool orientacao)
    {
        txtToast.Text = msg;
        txtToastIcone.Text = orientacao ? "\uE946" : "\uE73E";
        bdToast.Background = orientacao
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x53, 0x00))
            : (System.Windows.Media.Brush)FindResource("Sucesso");
        timerToast.Interval = TimeSpan.FromSeconds(orientacao ? 9 : 2.5);
        bdToast.Visibility = Visibility.Visible;
        timerToast.Stop();
        timerToast.Start();
    }

    Formulario? FormularioDaAba(object? aba) =>
        aba == tabCargos ? fCargo : aba == tabColab ? fColab : aba == tabServ ? fServ :
        aba == tabGrupo ? fGrupo : aba == tabRod ? fRod : aba == tabConfig ? fConfig : null;

    /// <summary>
    /// Se o formulário tem alterações não salvas, pergunta o que fazer.
    /// Devolve true se pode continuar (salvou ou descartou) e false se o usuário cancelou ou o salvamento falhou.
    /// </summary>
    bool PodeSair(Formulario? f)
    {
        if (f == null || ignorarNavegacao || !f.Alterado) return true;
        var r = MessageBox.Show($"Você alterou {f.Descricao} e ainda não salvou.\n\nDeseja salvar as alterações?",
                                "Alterações não salvas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.No) return true;
        if (r != MessageBoxResult.Yes) return false;

        ignorarNavegacao = true;
        try { return f.Salvar(); }
        finally { ignorarNavegacao = false; }
    }

    /// <summary>Muda a seleção da lista sem disparar a pergunta de alterações.</summary>
    void Reselecionar(ListBox lb, object? item)
    {
        ignorarNavegacao = true;
        lb.SelectedItem = item;
        ignorarNavegacao = false;
    }

    // Retratos do formulário: se mudarem em relação ao último carregamento/salvamento, há alterações.
    string EstadoColab() =>
        $"{txtColabNome.Text.Trim()}|{FormatarTelefone(txtColabTel.Text)}|" +
        string.Join(",", wpColabCargos.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => x.Tag).OrderBy(x => x.ToString()));

    string EstadoServ() =>
        $"{txtServNome.Text.Trim()}|{string.Join(",", DiasMarcados())}|{cbServSemana.SelectedValue}|{cbServHora.SelectedItem}:{cbServMin.SelectedItem}";

    string EstadoGrupo() =>
        $"{(cbGrupoServico.SelectedItem as Servico)?.Id}|{string.Join(",", DiasGrupoMarcados())}|" +
        $"{(cbGrupoCargo.SelectedItem as OpcaoCargo)?.Id}";

    string EstadoRod() =>
        $"{txtRodNome.Text.Trim()}|{txtRodTituloPdf.Text.Trim()}|{dpRodInicio.SelectedDate:yyyyMMdd}|" +
        $"{string.Join(",", locaisEdicao)}|{string.Join(",", opcoesGrupo.Where(o => o.Selecionado).Select(o => o.Item.Id))}";

    static void Erro(string msg) =>
        MessageBox.Show(msg, "Atenção", MessageBoxButton.OK, MessageBoxImage.Warning);

    static bool Confirmar(string msg) =>
        MessageBox.Show(msg, "Confirmar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    static string Plural(int n, string um, string varios) => n == 1 ? $"1 {um}" : $"{n} {varios}";

    string NomesCargos(IEnumerable<Guid> ids) =>
        string.Join(", ", ids.Select(id => dados.Cargos.FirstOrDefault(c => c.Id == id)?.Nome)
                             .Where(n => n != null).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));

    /// <summary>Textos de apoio das listas (colaboradores, cargos, grupos e rodízios) e nomes automáticos dos grupos.</summary>
    void AtualizarResumos()
    {
        NomeGrupo.Atualizar(dados);
        foreach (var c in dados.Colaboradores)
        {
            c.Detalhe = string.Join(" • ", new[] { NomesCargos(c.CargoIds), c.Telefone }.Where(t => !string.IsNullOrWhiteSpace(t)));
            var cargos = string.Join(" • ", c.CargoIds.Select(id => dados.Cargos.FirstOrDefault(x => x.Id == id)?.Nome)
                                                      .OfType<string>().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
            c.GrupoCargo = cargos.Length == 0 ? "Sem cargo" : cargos;
            c.OrdemCargo = (cargos.Length == 0 ? "1|" : "0|") + cargos;
        }
        foreach (var cg in dados.Cargos)
            cg.Resumo = Plural(dados.Colaboradores.Count(c => c.CargoIds.Contains(cg.Id)), "colaborador", "colaboradores");

        foreach (var g in dados.Grupos)
        {
            var s = dados.Servicos.FirstOrDefault(x => x.Id == g.ServicoId);
            var membros = g.IdsColaboradores.Select(id => dados.Colaboradores.FirstOrDefault(c => c.Id == id))
                                            .OfType<Colaborador>().OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
            int n = membros.Count, comExcecao = g.Membros.Count(m => m.Excecoes.Count > 0);
            var rodizios = dados.Rodizios.Where(r => r.GrupoIds.Contains(g.Id)).Select(r => r.Nome).ToList();

            g.NomeServico = s == null ? "Sem evento" : s.Descricao;
            g.Quantidade = n;
            g.Vazio = n == 0;
            g.TemExcecao = comExcecao > 0;
            g.ForaDeRodizio = rodizios.Count == 0;
            g.Resumo = Plural(n, "pessoa", "pessoas") + (comExcecao > 0 ? $" • {comExcecao} com exceção" : "");

            // Ordem na lista: primeiro dia da semana em que o grupo atende, cargo, nome (com a letra).
            var dias = s?.DiasSemana.Distinct().Where(g.AtendeDia).Select(d => ((int)d + 6) % 7).DefaultIfEmpty(7).Min() ?? 7;
            var cargo = g.CargoId is Guid cid ? dados.Cargos.FirstOrDefault(c => c.Id == cid)?.Nome ?? "" : "";
            g.Ordem = $"{dias}|{cargo}|{g.Nome}";

            // Prévia: primeiros nomes e em quais rodízios o grupo está.
            var nomes = n == 0 ? "Nenhum colaborador"
                : string.Join(", ", membros.Take(3).Select(c => c.Nome)) + (n > 3 ? $" +{n - 3}" : "");
            g.Nomes = n == 0 ? "Nenhum colaborador" : string.Join(", ", membros.Select(c => c.Nome));
            g.Previa = nomes + (rodizios.Count > 0 ? " · em: " + string.Join(", ", rodizios) : " · fora das escalas");
        }
        foreach (var r in dados.Rodizios)
        {
            r.Resumo = $"{Plural(r.GrupoIds.Count, "grupo", "grupos")} • {Plural(r.Locais.Count, "posição", "posições")}";

            // Quando acontece: evento(s) e dias atendidos pelos grupos da escala.
            var gruposEsc = r.GrupoIds.Select(id => dados.Grupos.FirstOrDefault(g => g.Id == id)).OfType<Grupo>().ToList();
            var porServico = new List<(Servico Servico, List<DayOfWeek> Dias)>();
            foreach (var sid in gruposEsc.Select(g => g.ServicoId).Distinct())
            {
                if (dados.Servicos.FirstOrDefault(x => x.Id == sid) is not Servico sv) continue;
                var dias = gruposEsc.Where(g => g.ServicoId == sid)
                                    .SelectMany(g => sv.DiasSemana.Where(g.AtendeDia)).Distinct()
                                    .OrderBy(d => ((int)d + 6) % 7).ToList();
                porServico.Add((sv, dias));
            }
            r.Quando = porServico.Count switch
            {
                0 => "Nenhum grupo marcado",
                1 => $"{porServico[0].Servico.Nome} • {Util.DescricaoDia(porServico[0].Dias, porServico[0].Servico.SemanaDoMes)} " +
                     porServico[0].Servico.Horario.ToString(@"hh\:mm"),
                _ => string.Join(" + ", porServico.Select(x => x.Servico.Nome))
            };
            var primeiroDia = porServico.SelectMany(x => x.Dias).Select(d => ((int)d + 6) % 7).DefaultIfEmpty(7).Min();
            r.Ordem = $"{primeiroDia}|{r.Nome}";

            r.UltimoPdf = r.UltimoPdfInicio is DateTime ui && r.UltimoPdfFim is DateTime uf
                ? $"Último PDF: {ui:MM/yyyy} a {uf:MM/yyyy}" : "Nenhum PDF gerado";

            // Pendências desta escala (sem as gerais da capa, que valem para todas).
            var pend = CalcularPendencias(r, incluirGerais: false);
            r.TemErro = pend.Any(p => p.Grave);
            r.TemAviso = !r.TemErro && pend.Count > 0;
            r.TextoPendencia = pend.Count == 0 ? "" :
                (pend.Count == 1 ? "1 item para conferir: " : $"{pend.Count} itens para conferir. Ex.: ") +
                pend.OrderByDescending(p => p.Grave).First().Texto;
        }

        Atualizar(dados.Colaboradores);
        Atualizar(dados.Cargos);
        Atualizar(dados.Grupos);
        Atualizar(dados.Rodizios);
        AtualizarContagemColab();
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, tabs)) return;   // ignora eventos das listas internas
        if (dados is null) return;                              // ainda inicializando
        if (ignorarNavegacao) return;

        // Saindo de uma tela com alterações não salvas: pergunta (e volta, se cancelar).
        var nova = tabs.SelectedItem as TabItem;
        if (abaAtual != null && nova != abaAtual && !PodeSair(FormularioDaAba(abaAtual)))
        {
            var voltar = abaAtual;
            Dispatcher.InvokeAsync(() =>
            {
                ignorarNavegacao = true;
                tabs.SelectedItem = voltar;
                ignorarNavegacao = false;
            });
            return;
        }
        abaAtual = nova;

        // Atualiza listas dependentes ao entrar na aba (ex.: novo cargo aparece em Colaboradores).
        Atualizar(dados.Servicos);
        AtualizarResumos();
        var aba = tabs.SelectedItem;
        if (aba == tabInicio) AtualizarInicio();
        else if (aba == tabColab) MontarCargosColab();
        else if (aba == tabCargos) CarregarCargo();
        else if (aba == tabGrupo) CarregarGrupo();
        else if (aba == tabRod) CarregarRod();
        AtualizarResumoGerar();
    }

    /// <summary>Atalhos: Ctrl+S salva e Ctrl+N cria um novo item na aba atual.</summary>
    void Janela_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        if (e.Key == Key.S)
        {
            // Tira o foco do campo atual para garantir que o texto digitado seja considerado.
            Keyboard.FocusedElement?.RaiseEvent(new RoutedEventArgs(LostFocusEvent));
            var aba = tabs.SelectedItem;
            if (aba == tabColab) SalvarColab_Click(this, e);
            else if (aba == tabCargos) SalvarCargo_Click(this, e);
            else if (aba == tabServ) SalvarServ_Click(this, e);
            else if (aba == tabGrupo) SalvarGrupo_Click(this, e);
            else if (aba == tabRod) SalvarRod_Click(this, e);
            else if (aba == tabConfig) SalvarConfig_Click(this, e);
            else return;
            e.Handled = true;
        }
        else if (e.Key == Key.N)
        {
            var aba = tabs.SelectedItem;
            if (aba == tabColab) NovoColab_Click(this, e);
            else if (aba == tabCargos) NovoCargo_Click(this, e);
            else if (aba == tabServ) NovoServ_Click(this, e);
            else if (aba == tabGrupo) NovoGrupo_Click(this, e);
            else if (aba == tabRod) NovoRod_Click(this, e);
            else return;
            e.Handled = true;
        }
    }

    // ───────────────────────── 1. Colaboradores ─────────────────────────

    bool FiltroColab(object o)
    {
        var termo = txtBuscaColab?.Text.Trim() ?? "";
        if (termo.Length == 0 || o is not Colaborador c) return true;
        var digitos = new string(termo.Where(char.IsDigit).ToArray());
        return c.Nome.Contains(termo, StringComparison.CurrentCultureIgnoreCase)
               || c.Detalhe.Contains(termo, StringComparison.CurrentCultureIgnoreCase)
               || (digitos.Length > 0 && new string(c.Telefone.Where(char.IsDigit).ToArray()).Contains(digitos));
    }

    readonly HashSet<string> secoesColabFechadas = new();

    /// <summary>Mantém fechadas as seções de cargo que o usuário fechou.</summary>
    void SecaoColab_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander ex && ex.DataContext is CollectionViewGroup secao)
            ex.IsExpanded = txtBuscaColab.Text.Trim().Length > 0 || !secoesColabFechadas.Contains(secao.Name?.ToString() ?? "");
    }

    void SecaoColab_Mudou(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander ex || ex.DataContext is not CollectionViewGroup secao || !ex.IsLoaded) return;
        if (txtBuscaColab.Text.Trim().Length > 0) return;   // durante a busca tudo fica aberto
        var nome = secao.Name?.ToString() ?? "";
        if (ex.IsExpanded) secoesColabFechadas.Remove(nome); else secoesColabFechadas.Add(nome);
    }

    void BuscaColab_Changed(object sender, TextChangedEventArgs e)
    {
        ignorarNavegacao = true;
        Atualizar(dados.Colaboradores);
        if (colabAtual != null && lbColab.Items.Contains(colabAtual)) lbColab.SelectedItem = colabAtual;
        ignorarNavegacao = false;
        AtualizarContagemColab();
    }

    void AtualizarContagemColab()
    {
        if (txtContColab == null) return;
        int total = dados.Colaboradores.Count, visiveis = lbColab.Items.Count;
        txtContColab.Text = visiveis == total
            ? Plural(total, "colaborador", "colaboradores")
            : $"{visiveis} de {total} colaboradores";
    }

    void LbColab_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ignorarNavegacao) return;
        var destino = lbColab.SelectedItem as Colaborador;
        if (destino == colabAtual) return;
        if (!PodeSair(fColab)) { Reselecionar(lbColab, colabAtual); return; }
        colabAtual = destino;
        CarregarColab();
        if (lbColab.SelectedItem != destino) Reselecionar(lbColab, destino);
    }

    void CarregarColab()
    {
        txtColabNome.Text = colabAtual?.Nome ?? "";
        txtColabTel.Text = colabAtual?.Telefone ?? "";
        MontarCargosColab();
        txtColabTitulo.Text = colabAtual?.Nome ?? "Novo colaborador";
        btnExcluirColab.Visibility = colabAtual == null ? Visibility.Collapsed : Visibility.Visible;

        var grupos = colabAtual == null
            ? new List<string>()
            : dados.Grupos.Where(g => g.IdsColaboradores.Contains(colabAtual.Id))
                          .Select(g => g.Nome).OrderBy(n => n).ToList();
        txtColabGrupos.Text = colabAtual == null ? ""
            : grupos.Count == 0 ? "Ainda não participa de nenhum grupo."
            : "Participa de: " + string.Join(", ", grupos);
        fColab.MarcarSalvo();
    }

    /// <summary>Cargos para marcar no colaborador (um botão por cargo cadastrado).</summary>
    void MontarCargosColab()
    {
        if (wpColabCargos == null) return;
        wpColabCargos.Children.Clear();
        foreach (var cg in dados.Cargos.OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase))
            wpColabCargos.Children.Add(new CheckBox
            {
                Content = cg.Nome,
                Tag = cg.Id,
                IsChecked = colabAtual?.CargoIds.Contains(cg.Id) == true,
                Style = (Style)FindResource("Pilula")
            });
        txtColabCargosDica.Text = dados.Cargos.Count == 0
            ? "Nenhum cargo cadastrado ainda. Use \"Gerenciar cargos\" para criar (opcional)."
            : "Clique para marcar um ou mais cargos (opcional).";
    }

    void IrParaCargos_Click(object sender, RoutedEventArgs e) => tabs.SelectedItem = tabCargos;

    /// <summary>Formata telefones brasileiros: (69) 99999-9999 ou (69) 9999-9999.</summary>
    static string FormatarTelefone(string tel)
    {
        var d = new string(tel.Where(char.IsDigit).ToArray());
        if (d.StartsWith("55") && d.Length >= 12) d = d[2..];   // remove código do país
        return d.Length switch
        {
            11 => $"({d[..2]}) {d[2..7]}-{d[7..]}",
            10 => $"({d[..2]}) {d[2..6]}-{d[6..]}",
            9 => $"{d[..5]}-{d[5..]}",
            8 => $"{d[..4]}-{d[4..]}",
            _ => tel.Trim()
        };
    }

    void Telefone_LostFocus(object sender, RoutedEventArgs e) =>
        txtColabTel.Text = FormatarTelefone(txtColabTel.Text);

    void NovoColab_Click(object sender, RoutedEventArgs e)
    {
        if (!PodeSair(fColab)) return;
        Reselecionar(lbColab, null);
        colabAtual = null;
        CarregarColab();
        txtColabNome.Focus();
    }

    void SalvarColab_Click(object sender, RoutedEventArgs e) => SalvarColab();

    /// <summary>Salva o formulário; devolve false se faltou algo (já avisando o usuário).</summary>
    bool SalvarColab()
    {
        var nome = txtColabNome.Text.Trim();
        if (nome.Length == 0) { Erro("Informe o nome do colaborador."); txtColabNome.Focus(); return false; }

        var duplicado = dados.Colaboradores.Any(c => c != colabAtual &&
            string.Equals(c.Nome, nome, StringComparison.CurrentCultureIgnoreCase));
        if (duplicado && !Confirmar("Já existe um colaborador com esse nome. Salvar mesmo assim?")) return false;

        bool novo = colabAtual == null;
        var c = colabAtual;
        if (c == null) { c = new Colaborador(); dados.Colaboradores.Add(c); }
        c.Nome = nome;
        c.Telefone = FormatarTelefone(txtColabTel.Text);
        c.CargoIds = wpColabCargos.Children.OfType<CheckBox>()
            .Where(x => x.IsChecked == true).Select(x => (Guid)x.Tag).ToList();

        if (!Persistir()) return false;
        fColab.MarcarSalvo();
        AtualizarResumos();

        if (novo)
        {
            // Já deixa o formulário pronto para o próximo cadastro.
            Avisar($"{c.Nome} cadastrado(a)");
            NovoColab_Click(this, new RoutedEventArgs());
        }
        else
        {
            lbColab.SelectedItem = c;
            txtColabTitulo.Text = c.Nome;
            Avisar("Colaborador salvo");
        }
        return true;
    }

    void ExcluirColab_Click(object sender, RoutedEventArgs e)
    {
        if (colabAtual == null) return;
        if (!Confirmar($"Excluir \"{colabAtual.Nome}\"? Ele(a) também será removido(a) dos grupos.")) return;

        var nome = colabAtual.Nome;
        foreach (var g in dados.Grupos) g.Membros.RemoveAll(m => m.ColaboradorId == colabAtual.Id);
        ignorarNavegacao = true;
        dados.Colaboradores.Remove(colabAtual);
        lbColab.SelectedItem = null;
        ignorarNavegacao = false;
        colabAtual = null;
        CarregarColab();
        if (!Persistir()) return;
        AtualizarResumos();
        Avisar($"{nome} excluído(a)");
    }

    // ───────────────────────── Cargos ─────────────────────────

    void LbCargo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ignorarNavegacao) return;
        var destino = lbCargo.SelectedItem as Cargo;
        if (destino == cargoAtual) return;
        if (!PodeSair(fCargo)) { Reselecionar(lbCargo, cargoAtual); return; }
        cargoAtual = destino;
        CarregarCargo();
        if (lbCargo.SelectedItem != destino) Reselecionar(lbCargo, destino);
    }

    void CarregarCargo()
    {
        if (cargoAtual != null && !dados.Cargos.Contains(cargoAtual)) cargoAtual = null;
        txtCargoNome.Text = cargoAtual?.Nome ?? "";
        fCargo.MarcarSalvo();
        txtCargoTitulo.Text = cargoAtual?.Nome ?? "Novo cargo";
        btnExcluirCargo.Visibility = cargoAtual == null ? Visibility.Collapsed : Visibility.Visible;

        paginaCargo = 0;
        pnCargoColabs.Visibility = cargoAtual == null ? Visibility.Collapsed : Visibility.Visible;
        if (cargoAtual == null) { txtCargoUso.Text = ""; return; }
        int colabs = dados.Colaboradores.Count(c => c.CargoIds.Contains(cargoAtual.Id));
        int grupos = dados.Grupos.Count(g => g.CargoId == cargoAtual.Id);
        txtCargoUso.Text = $"{Plural(colabs, "colaborador", "colaboradores")} com este cargo • usado em {Plural(grupos, "grupo", "grupos")}.";
        MostrarPaginaCargo();
    }

    List<Colaborador> ColaboradoresDoCargo(Cargo cargo) =>
        dados.Colaboradores.Where(c => c.CargoIds.Contains(cargo.Id))
                           .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Mostra a página atual da lista de colaboradores do cargo (20 por página).</summary>
    void MostrarPaginaCargo()
    {
        if (cargoAtual == null) return;
        var todos = ColaboradoresDoCargo(cargoAtual);
        int paginas = Math.Max(1, (int)Math.Ceiling(todos.Count / (double)ItensPorPagina));
        paginaCargo = Math.Clamp(paginaCargo, 0, paginas - 1);

        lbCargoColabs.ItemsSource = todos.Skip(paginaCargo * ItensPorPagina).Take(ItensPorPagina).ToList();
        txtPagina.Text = $"Página {paginaCargo + 1} de {paginas}";
        btnPagAnterior.IsEnabled = paginaCargo > 0;
        btnPagProxima.IsEnabled = paginaCargo < paginas - 1;
        txtCargoTotal.Text = todos.Count == 0 ? "" :
            $"{paginaCargo * ItensPorPagina + 1}–{Math.Min(todos.Count, (paginaCargo + 1) * ItensPorPagina)} de {todos.Count}";
        btnPdfCargo.IsEnabled = todos.Count > 0;
    }

    void PaginaAnterior_Click(object sender, RoutedEventArgs e) { paginaCargo--; MostrarPaginaCargo(); }
    void ProximaPagina_Click(object sender, RoutedEventArgs e) { paginaCargo++; MostrarPaginaCargo(); }

    /// <summary>Gera (na pasta dos PDFs) uma lista simples dos colaboradores do cargo e abre o arquivo.</summary>
    void PdfCargo_Click(object sender, RoutedEventArgs e)
    {
        if (cargoAtual == null) return;
        var lista = ColaboradoresDoCargo(cargoAtual);
        if (lista.Count == 0) { Erro("Nenhum colaborador tem este cargo."); return; }

        string caminho;
        Mouse.OverrideCursor = Cursors.Wait;
        try { caminho = ArquivoPdf.SalvarListaCargo(cargoAtual, lista, dados.Config); }
        catch (Exception ex) { Mouse.OverrideCursor = null; Erro("Não foi possível gerar o PDF.\n\n" + ex.Message); return; }
        finally { Mouse.OverrideCursor = null; }

        Avisar("Lista salva: " + Path.GetFileName(caminho));
        ArquivoPdf.Abrir(caminho);
    }

    void NovoCargo_Click(object sender, RoutedEventArgs e)
    {
        if (!PodeSair(fCargo)) return;
        Reselecionar(lbCargo, null);
        cargoAtual = null;
        CarregarCargo();
        txtCargoNome.Focus();
    }

    void SalvarCargo_Click(object sender, RoutedEventArgs e) => SalvarCargo();

    /// <summary>Salva o formulário; devolve false se faltou algo (já avisando o usuário).</summary>
    bool SalvarCargo()
    {
        var nome = txtCargoNome.Text.Trim();
        if (nome.Length == 0) { Erro("Informe o nome do cargo."); txtCargoNome.Focus(); return false; }
        if (dados.Cargos.Any(c => c != cargoAtual && string.Equals(c.Nome, nome, StringComparison.CurrentCultureIgnoreCase)))
        { Erro("Já existe um cargo com esse nome."); return false; }

        bool novo = cargoAtual == null;
        var cg = cargoAtual;
        if (cg == null) { cg = new Cargo(); dados.Cargos.Add(cg); }
        cg.Nome = nome;

        if (!Persistir()) return false;
        fCargo.MarcarSalvo();
        AtualizarResumos();
        if (novo)
        {
            Avisar($"Cargo \"{cg.Nome}\" criado");
            NovoCargo_Click(this, new RoutedEventArgs());
        }
        else
        {
            lbCargo.SelectedItem = cg;
            txtCargoTitulo.Text = cg.Nome;
            Avisar("Cargo salvo");
        }
        return true;
    }

    void ExcluirCargo_Click(object sender, RoutedEventArgs e)
    {
        if (cargoAtual == null) return;
        int colabs = dados.Colaboradores.Count(c => c.CargoIds.Contains(cargoAtual.Id));
        int grupos = dados.Grupos.Count(g => g.CargoId == cargoAtual.Id);
        var detalhe = colabs + grupos == 0 ? ""
            : $"\n\nEle será retirado de {Plural(colabs, "colaborador", "colaboradores")} e de {Plural(grupos, "grupo", "grupos")} " +
              "(esses grupos passam a aceitar qualquer cargo). Ninguém sai dos grupos.";
        if (!Confirmar($"Excluir o cargo \"{cargoAtual.Nome}\"?{detalhe}")) return;

        var id = cargoAtual.Id;
        foreach (var c in dados.Colaboradores) c.CargoIds.Remove(id);
        foreach (var g in dados.Grupos) if (g.CargoId == id) g.CargoId = null;
        ignorarNavegacao = true;
        dados.Cargos.Remove(cargoAtual);
        lbCargo.SelectedItem = null;
        ignorarNavegacao = false;
        cargoAtual = null;
        CarregarCargo();
        if (!Persistir()) return;
        AtualizarResumos();
        Avisar("Cargo excluído");
    }

    // ───────────────────────── 2. Eventos ─────────────────────────

    void LbServ_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ignorarNavegacao) return;
        var destino = lbServ.SelectedItem as Servico;
        if (destino == servAtual) return;
        if (!PodeSair(fServ)) { Reselecionar(lbServ, servAtual); return; }
        servAtual = destino;
        CarregarServ();
        if (lbServ.SelectedItem != destino) Reselecionar(lbServ, destino);
    }

    IEnumerable<(CheckBox Caixa, DayOfWeek Dia)> CaixasDias() => new[]
    {
        (chkSeg, DayOfWeek.Monday), (chkTer, DayOfWeek.Tuesday), (chkQua, DayOfWeek.Wednesday),
        (chkQui, DayOfWeek.Thursday), (chkSex, DayOfWeek.Friday), (chkSab, DayOfWeek.Saturday),
        (chkDom, DayOfWeek.Sunday)
    };

    List<DayOfWeek> DiasMarcados() =>
        CaixasDias().Where(x => x.Caixa.IsChecked == true).Select(x => x.Dia).ToList();

    void CarregarServ()
    {
        carregando = true;
        txtServNome.Text = servAtual?.Nome ?? "";
        foreach (var (caixa, dia) in CaixasDias())
            caixa.IsChecked = servAtual != null
                ? servAtual.DiasSemana.Contains(dia)
                : dia == DayOfWeek.Sunday;
        cbServSemana.SelectedValue = servAtual?.SemanaDoMes ?? 0;

        var hora = servAtual?.Horario ?? new TimeSpan(19, 0, 0);
        var min = hora.Minutes.ToString("00");
        if (!minutos.Contains(min))
        {
            // Minuto fora dos intervalos de 5: inclui na lista para não perder o valor salvo.
            minutos.Add(min);
            minutos.Sort();
            cbServMin.ItemsSource = null;
            cbServMin.ItemsSource = minutos;
        }
        cbServHora.SelectedItem = hora.Hours.ToString("00");
        cbServMin.SelectedItem = min;

        txtServTitulo.Text = servAtual?.Nome ?? "Novo evento";
        btnExcluirServ.Visibility = servAtual == null ? Visibility.Collapsed : Visibility.Visible;
        carregando = false;
        AtualizarResumoServ();
        fServ.MarcarSalvo();
    }

    void Servico_Changed(object sender, RoutedEventArgs e)
    {
        if (!carregando) AtualizarResumoServ();
    }

    /// <summary>Mostra, em linguagem simples, quando o evento acontece.</summary>
    void AtualizarResumoServ()
    {
        if (txtServResumo == null) return;
        var dias = DiasMarcados();

        if (dias.Count == 0) { txtServResumo.Text = "Marque ao menos um dia da semana."; return; }

        int semana = cbServSemana.SelectedValue is int sm ? sm : 0;
        var quando = Util.DescricaoDia(dias, semana);
        var hora = $"{cbServHora.SelectedItem ?? "19"}:{cbServMin.SelectedItem ?? "00"}";
        txtServResumo.Text = semana < 1
            ? $"Acontece toda semana: {quando}, às {hora}."
            : $"Acontece uma vez por mês: {quando}, às {hora}.";
    }

    void NovoServ_Click(object sender, RoutedEventArgs e)
    {
        if (!PodeSair(fServ)) return;
        Reselecionar(lbServ, null);
        servAtual = null;
        CarregarServ();
        txtServNome.Focus();
    }

    void SalvarServ_Click(object sender, RoutedEventArgs e) => SalvarServ();

    /// <summary>Salva o formulário; devolve false se faltou algo (já avisando o usuário).</summary>
    bool SalvarServ()
    {
        var nome = txtServNome.Text.Trim();
        if (nome.Length == 0) { Erro("Informe o nome do evento."); txtServNome.Focus(); return false; }
        var dias = DiasMarcados();
        if (dias.Count == 0) { Erro("Marque ao menos um dia da semana."); return false; }
        int semana = cbServSemana.SelectedValue is int sm ? sm : 0;
        if (cbServHora.SelectedItem is not string h || cbServMin.SelectedItem is not string m)
        { Erro("Escolha o horário do evento."); return false; }

        var s = servAtual;
        if (s == null) { s = new Servico(); dados.Servicos.Add(s); }
        s.Nome = nome;
        s.DiasSemana = dias;
        s.SemanaDoMes = semana;
        s.Horario = new TimeSpan(int.Parse(h), int.Parse(m), 0);

        if (!Persistir()) return false;
        fServ.MarcarSalvo();
        Atualizar(dados.Servicos);
        AtualizarResumos();
        lbServ.SelectedItem = s;
        txtServTitulo.Text = s.Nome;
        Avisar("Evento salvo");
        return true;
    }

    void ExcluirServ_Click(object sender, RoutedEventArgs e)
    {
        if (servAtual == null) return;
        var usados = dados.Grupos.Where(g => g.ServicoId == servAtual.Id).Select(g => g.Nome).ToList();
        if (usados.Count > 0)
        {
            Erro("Este evento está em uso pelos grupos: " + string.Join(", ", usados) +
                 ".\nAltere ou exclua esses grupos primeiro.");
            return;
        }
        if (!Confirmar($"Excluir o evento \"{servAtual.Nome}\"?")) return;

        ignorarNavegacao = true;
        dados.Servicos.Remove(servAtual);
        lbServ.SelectedItem = null;
        ignorarNavegacao = false;
        servAtual = null;
        CarregarServ();
        if (Persistir()) Avisar("Evento excluído");
    }

    // ───────────────────────── 3. Grupos ─────────────────────────
    // Página única: dados do grupo (nome, evento, dias e cargo, com botão Salvar) e, abaixo,
    // os colaboradores (busca pelo cargo, um clique para incluir, exceções), salvos automaticamente.

    readonly ObservableCollection<MembroEdicao> membrosEdicao = new();

    void LbGrupo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ignorarNavegacao) return;
        var destino = lbGrupo.SelectedItem as Grupo;
        if (destino == grupoAtual) return;
        if (!PodeSair(fGrupo)) { Reselecionar(lbGrupo, grupoAtual); return; }
        grupoAtual = destino;
        CarregarGrupo();
        if (lbGrupo.SelectedItem != destino) Reselecionar(lbGrupo, destino);
    }

    void CarregarGrupo()
    {
        if (grupoAtual != null && !dados.Grupos.Contains(grupoAtual)) grupoAtual = null;

        cbGrupoServico.SelectedItem = grupoAtual == null
            ? null
            : dados.Servicos.FirstOrDefault(s => s.Id == grupoAtual.ServicoId);

        var cargos = new List<OpcaoCargo> { new(null, "Qualquer colaborador") };
        cargos.AddRange(dados.Cargos.OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)
                                    .Select(c => new OpcaoCargo(c.Id, c.Nome)));
        cbGrupoCargo.ItemsSource = cargos;
        cbGrupoCargo.SelectedItem = cargos.FirstOrDefault(c => c.Id == grupoAtual?.CargoId) ?? cargos[0];

        txtGrupoTitulo.Text = grupoAtual == null ? "Novo grupo" : grupoAtual.Nome;
        btnExcluirGrupo.Visibility = grupoAtual == null ? Visibility.Collapsed : Visibility.Visible;
        btnDuplicarGrupo.Visibility = btnExcluirGrupo.Visibility;

        membrosEdicao.Clear();
        foreach (var m in grupoAtual?.Membros ?? new List<MembroGrupo>())
            if (dados.Colaboradores.FirstOrDefault(x => x.Id == m.ColaboradorId) is Colaborador colab)
                membrosEdicao.Add(new MembroEdicao(colab, m.Excecoes.Select(x => new Excecao { Dia = x.Dia, Semana = x.Semana }).ToList()));
        OrdenarMembros();

        MontarDiasGrupo();
        txtBuscaGrupoColab.Text = "";

        AtualizarAreaMembros();
        fGrupo.MarcarSalvo();
        AtualizarTituloGrupo();
    }

    // ── Lista de grupos: busca e seções recolhíveis ──

    /// <summary>Busca por cargo, dia, evento ou nome de colaborador do grupo.</summary>
    bool FiltroGrupo(object o)
    {
        var termo = txtBuscaGrupo?.Text.Trim() ?? "";
        if (termo.Length == 0 || o is not Grupo g) return true;
        bool Tem(string t) => t.Contains(termo, StringComparison.CurrentCultureIgnoreCase);
        return Tem(g.Nome) || Tem(g.NomeServico) ||
               g.IdsColaboradores.Any(id => dados.Colaboradores.FirstOrDefault(c => c.Id == id) is Colaborador c && Tem(c.Nome));
    }

    void BuscaGrupo_Changed(object sender, TextChangedEventArgs e)
    {
        ignorarNavegacao = true;   // filtrar a lista não conta como trocar de grupo
        Atualizar(dados.Grupos);
        if (grupoAtual != null && lbGrupo.Items.Contains(grupoAtual)) lbGrupo.SelectedItem = grupoAtual;
        ignorarNavegacao = false;
        txtSemGrupos.Text = txtBuscaGrupo.Text.Trim().Length == 0 ? "Nenhum grupo cadastrado." : "Nenhum grupo encontrado.";
    }

    readonly HashSet<string> secoesFechadas = new();

    /// <summary>Mantém fechadas as seções que o usuário fechou (a lista é redesenhada a cada salvamento).</summary>
    void SecaoGrupo_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander ex && ex.DataContext is CollectionViewGroup grupo)
            ex.IsExpanded = txtBuscaGrupo.Text.Trim().Length > 0 || !secoesFechadas.Contains(grupo.Name?.ToString() ?? "");
    }

    void SecaoGrupo_Mudou(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander ex || ex.DataContext is not CollectionViewGroup grupo || !ex.IsLoaded) return;
        if (txtBuscaGrupo.Text.Trim().Length > 0) return;   // durante a busca tudo fica aberto
        var nome = grupo.Name?.ToString() ?? "";
        if (ex.IsExpanded) secoesFechadas.Remove(nome); else secoesFechadas.Add(nome);
    }

    void GrupoServico_Changed(object sender, SelectionChangedEventArgs e)
    {
        MontarDiasGrupo();
        AtualizarTituloGrupo();
    }

    /// <summary>Mostra no título o nome que o grupo terá (evento • cargo • dia), conforme o que está na tela.</summary>
    void AtualizarTituloGrupo()
    {
        if (txtGrupoTitulo == null || dados is null) return;
        if (grupoAtual != null && !fGrupo.Alterado) { txtGrupoTitulo.Text = grupoAtual.Nome; return; }
        if (cbGrupoServico.SelectedItem is not Servico servico) { txtGrupoTitulo.Text = grupoAtual?.Nome ?? "Novo grupo"; return; }
        var cargo = (cbGrupoCargo.SelectedItem as OpcaoCargo)?.Id is Guid id ? dados.Cargos.FirstOrDefault(c => c.Id == id) : null;
        txtGrupoTitulo.Text = NomeGrupo.Montar(servico, cargo, DiasGrupoMarcados()).Completo;
    }

    /// <summary>Mostra os dias do evento escolhido para marcar em quais o grupo atende.</summary>
    void MontarDiasGrupo()
    {
        if (wpGrupoDias == null) return;
        wpGrupoDias.Children.Clear();
        var servico = cbGrupoServico.SelectedItem as Servico;
        var dias = servico?.DiasSemana.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList() ?? new List<DayOfWeek>();
        spGrupoDias.Visibility = dias.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        var marcados = grupoAtual?.DiasSemana ?? new List<DayOfWeek>();
        foreach (var d in dias)
        {
            var pilula = new CheckBox
            {
                Content = Util.NomeDia(d),
                Tag = d,
                IsChecked = marcados.Contains(d),
                Style = (Style)FindResource("Pilula")
            };
            pilula.Click += (_, _) => AtualizarTituloGrupo();
            wpGrupoDias.Children.Add(pilula);
        }
    }

    /// <summary>Dias marcados para o grupo; vazio quando nenhum ou todos estão marcados (= todos os dias).</summary>
    List<DayOfWeek> DiasGrupoMarcados()
    {
        if (spGrupoDias.Visibility != Visibility.Visible) return new List<DayOfWeek>();
        var caixas = wpGrupoDias.Children.OfType<CheckBox>().ToList();
        var marcados = caixas.Where(c => c.IsChecked == true).Select(c => (DayOfWeek)c.Tag).ToList();
        return marcados.Count == caixas.Count ? new List<DayOfWeek>() : marcados;
    }

    /// <summary>Dias em que o grupo realmente atende (os marcados ou, se nenhum, todos os do evento).</summary>
    List<DayOfWeek> DiasEfetivosGrupo()
    {
        var servico = cbGrupoServico.SelectedItem as Servico;
        var marcados = DiasGrupoMarcados();
        var dias = marcados.Count > 0 ? marcados : servico?.DiasSemana.Distinct().ToList() ?? new List<DayOfWeek>();
        return dias.OrderBy(d => ((int)d + 6) % 7).ToList();
    }


    /// <summary>
    /// A parte de colaboradores só fica ativa depois que o grupo existe (dados salvos);
    /// num grupo novo aparece a orientação para salvar primeiro.
    /// </summary>
    void AtualizarAreaMembros()
    {
        bool existe = grupoAtual != null;
        gridMembros.IsEnabled = existe;
        gridMembros.Opacity = existe ? 1 : 0.25;
        bdSalveAntes.Visibility = existe ? Visibility.Collapsed : Visibility.Visible;
        AtualizarCandidatos();
        AtualizarContagemGrupo();
    }

    void GrupoCargo_Changed(object sender, SelectionChangedEventArgs e)
    {
        AtualizarCandidatos();
        AtualizarTituloGrupo();
    }

    /// <summary>Confere os dados do grupo; devolve o evento escolhido ou null (já avisando o que falta).</summary>
    Servico? ValidarDadosGrupo()
    {
        if (cbGrupoServico.SelectedItem is not Servico servico)
        {
            Erro("Selecione o evento que o grupo atende. Cadastre-o em Eventos, se necessário.");
            return null;
        }
        return servico;
    }

    // ── Colaboradores: busca e inclusão ──

    void BuscaGrupoColab_Changed(object sender, TextChangedEventArgs e) => AtualizarCandidatos();

    /// <summary>Colaboradores que podem ser incluídos: do cargo do grupo, ainda fora dele e que batem com a busca.</summary>
    void AtualizarCandidatos()
    {
        if (lbCandidatos == null || dados is null) return;
        var cargoId = (cbGrupoCargo.SelectedItem as OpcaoCargo)?.Id;
        var termo = txtBuscaGrupoColab.Text.Trim();
        var noGrupo = membrosEdicao.Select(m => m.Colab.Id).ToHashSet();

        var doCargo = dados.Colaboradores.Where(c => cargoId == null || c.CargoIds.Contains(cargoId.Value)).ToList();
        lbCandidatos.ItemsSource = doCargo
            .Where(c => !noGrupo.Contains(c.Id))
            .Where(c => termo.Length == 0 || c.Nome.Contains(termo, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        txtSemCandidatos.Text = doCargo.Count == 0
            ? "Nenhum colaborador tem o cargo deste grupo. Marque o cargo no cadastro do colaborador."
            : termo.Length > 0 ? "Ninguém encontrado com esse nome." : "Todos os colaboradores deste cargo já estão no grupo.";
        txtSemCandidatos.Visibility = lbCandidatos.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var nomeCargo = cargoId is Guid id ? dados.Cargos.FirstOrDefault(c => c.Id == id)?.Nome : null;
        txtDisponiveisTitulo.Text = (nomeCargo == null ? "Disponíveis" : $"Disponíveis — {nomeCargo}") + $" ({lbCandidatos.Items.Count})";
    }

    /// <summary>Um clique no nome inclui a pessoa no grupo (sem exceções) e salva na hora.</summary>
    void Candidato_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (lbCandidatos.SelectedItem is not Colaborador c || grupoAtual == null) return;
        membrosEdicao.Add(new MembroEdicao(c, new List<Excecao>()));
        OrdenarMembros();
        SalvarMembros($"{c.Nome} incluído(a) no grupo");
        AtualizarCandidatos();
    }

    /// <summary>Abre a janela de exceções da pessoa; ao confirmar, salva na hora.</summary>
    void EditarMembro_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not MembroEdicao m || grupoAtual == null) return;
        var servico = dados.Servicos.FirstOrDefault(s => s.Id == grupoAtual.ServicoId);
        if (servico == null) { Erro("Escolha o evento do grupo em \"Alterar dados\"."); return; }

        var janela = new ExcecoesWindow(this, m.Nome, DiasDoGrupoSalvo(), servico.SemanaDoMes, m.Excecoes);
        if (janela.ShowDialog() != true) return;

        m.Excecoes = janela.Resultado;
        OrdenarMembros();
        SalvarMembros(m.Excecoes.Count == 0 ? $"{m.Nome}: sem exceções" : $"Exceções de {m.Nome} salvas");
    }

    void RemoverMembro_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not MembroEdicao m) return;
        if (m.Excecoes.Count > 0 && !Confirmar($"Remover {m.Nome} do grupo? As exceções dele(a) também serão apagadas.")) return;
        membrosEdicao.Remove(m);
        SalvarMembros($"{m.Nome} removido(a) do grupo");
        AtualizarCandidatos();
    }

    /// <summary>Dias em que o grupo salvo atende (os marcados ou, se nenhum, todos os do evento).</summary>
    List<DayOfWeek> DiasDoGrupoSalvo()
    {
        if (grupoAtual == null) return new List<DayOfWeek>();
        var servico = dados.Servicos.FirstOrDefault(s => s.Id == grupoAtual.ServicoId);
        var dias = servico?.DiasSemana.Distinct().Where(grupoAtual.AtendeDia).ToList() ?? new List<DayOfWeek>();
        return dias.OrderBy(d => ((int)d + 6) % 7).ToList();
    }

    /// <summary>Grava na hora os colaboradores e as exceções do grupo.</summary>
    void SalvarMembros(string aviso)
    {
        if (grupoAtual == null) return;
        var dias = DiasDoGrupoSalvo();
        grupoAtual.Membros = membrosEdicao.Select(m => new MembroGrupo
        {
            ColaboradorId = m.Colab.Id,
            Excecoes = m.Excecoes.Where(x => dias.Contains(x.Dia)).Select(x => new Excecao { Dia = x.Dia, Semana = x.Semana }).ToList()
        }).ToList();
        if (!Persistir()) return;

        ignorarNavegacao = true;          // atualizar a lista da esquerda não conta como trocar de grupo
        AtualizarResumos();
        lbGrupo.SelectedItem = grupoAtual;
        ignorarNavegacao = false;
        AtualizarContagemGrupo();
        Avisar(aviso);
    }

    /// <summary>Reordena por nome (e redesenha a lista, atualizando os textos de exceções).</summary>
    void OrdenarMembros()
    {
        var ordem = membrosEdicao.OrderBy(m => m.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
        membrosEdicao.Clear();
        foreach (var m in ordem) membrosEdicao.Add(m);
    }

    void AtualizarContagemGrupo()
    {
        int n = membrosEdicao.Count, comExcecao = membrosEdicao.Count(m => m.Excecoes.Count > 0);
        txtGrupoContagem.Text = $"No grupo ({n})" + (comExcecao > 0 ? $" • {comExcecao} com exceção" : "");
    }

    void NovoGrupo_Click(object sender, RoutedEventArgs e)
    {
        if (!PodeSair(fGrupo)) return;
        Reselecionar(lbGrupo, null);
        grupoAtual = null;
        CarregarGrupo();
        cbGrupoServico.Focus();
    }

    void SalvarGrupo_Click(object sender, RoutedEventArgs e) => SalvarGrupo();

    /// <summary>Salva o formulário; devolve false se faltou algo (já avisando o usuário).</summary>
    bool SalvarGrupo()
    {
        if (ValidarDadosGrupo() is not Servico servico) return false;

        var g = grupoAtual;
        if (g == null) { g = new Grupo(); dados.Grupos.Add(g); }
        g.ServicoId = servico.Id;
        g.DiasSemana = DiasGrupoMarcados();
        g.CargoId = (cbGrupoCargo.SelectedItem as OpcaoCargo)?.Id;

        // Exceções só dos dias em que o grupo atende (ex.: se um dia foi desmarcado).
        var dias = DiasEfetivosGrupo();
        g.Membros = membrosEdicao.Select(m => new MembroGrupo
        {
            ColaboradorId = m.Colab.Id,
            Excecoes = m.Excecoes.Where(x => dias.Contains(x.Dia)).ToList()
        }).ToList();

        if (!Persistir()) return false;
        fGrupo.MarcarSalvo();
        AtualizarResumos();
        lbGrupo.SelectedItem = g;          // grupo novo: passa a ser o grupo aberto
        grupoAtual ??= g;
        txtGrupoTitulo.Text = g.Nome;
        btnExcluirGrupo.Visibility = btnDuplicarGrupo.Visibility = Visibility.Visible;
        AtualizarAreaMembros();
        Avisar("Grupo salvo");
        return true;
    }

    void ExcluirGrupo_Click(object sender, RoutedEventArgs e)
    {
        if (grupoAtual == null) return;
        if (!Confirmar($"Excluir o grupo \"{grupoAtual.Nome}\"? Ele também sairá das escalas.")) return;

        foreach (var r in dados.Rodizios) r.GrupoIds.Remove(grupoAtual.Id);
        ignorarNavegacao = true;
        dados.Grupos.Remove(grupoAtual);
        lbGrupo.SelectedItem = null;
        ignorarNavegacao = false;
        grupoAtual = null;
        CarregarGrupo();
        if (!Persistir()) return;
        AtualizarResumos();
        Avisar("Grupo excluído");
    }

    // ───────────────────────── 4. Rodízios ─────────────────────────

    void LbRod_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ignorarNavegacao) return;
        var destino = lbRod.SelectedItem as Rodizio;
        if (destino == rodAtual) return;
        if (!PodeSair(fRod)) { Reselecionar(lbRod, rodAtual); return; }
        rodAtual = destino;
        CarregarRod();
        if (lbRod.SelectedItem != destino) Reselecionar(lbRod, destino);
    }

    void CarregarRod()
    {
        pdfDaCopia = null;
        txtRodNome.Text = rodAtual?.Nome ?? "";
        txtRodTituloPdf.Text = rodAtual?.TituloPdf ?? "";
        dpRodInicio.SelectedDate = rodAtual?.InicioCiclo ?? DateTime.Today;
        txtRodTitulo.Text = rodAtual?.Nome ?? "Nova escala";
        txtRodSub.Text = rodAtual?.Quando ?? "Defina os grupos e as posições, salve e gere o PDF.";
        btnExcluirRod.Visibility = rodAtual == null ? Visibility.Collapsed : Visibility.Visible;
        btnDuplicarRod.Visibility = btnExcluirRod.Visibility;

        locaisEdicao.Clear();
        foreach (var l in rodAtual?.Locais ?? new List<string>()) locaisEdicao.Add(l);
        txtNovoLocal.Text = "";

        opcoesGrupo = dados.Grupos
            .OrderBy(g => g.NomeServico, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Ordem, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new Selecionavel<Grupo>
            {
                Item = g,
                Texto = g.Nome,
                Selecionado = rodAtual != null && rodAtual.GrupoIds.Contains(g.Id)
            }).ToList();
        MostrarGruposRod();
        fRod.MarcarSalvo();

        // Aparência e geração só para rodízio já salvo.
        bool salvo = rodAtual != null;
        gridGerar.Visibility = salvo ? Visibility.Visible : Visibility.Collapsed;
        bdSalveRod.Visibility = salvo ? Visibility.Collapsed : Visibility.Visible;
        tabRodAparencia.IsEnabled = salvo;
        tabRodVerif.IsEnabled = salvo;
        if (!salvo) tabsRod.SelectedItem = tabRodDados;
        CarregarConfigPdf();
        AtualizarResumoGerar();
    }

    /// <summary>Lista de grupos do rodízio separada por evento.</summary>
    void MostrarGruposRod()
    {
        var visao = new ListCollectionView(opcoesGrupo);
        visao.GroupDescriptions.Add(new PropertyGroupDescription("Item.NomeServico"));
        lbRodGrupos.ItemsSource = visao;
    }

    /// <summary>"Marcar todos" no título de um evento: marca todos os grupos dele (ou desmarca, se já estavam todos).</summary>
    void MarcarTodosGrupos_Click(object sender, RoutedEventArgs e)
    {
        var contexto = sender is FrameworkContentElement fce ? fce.DataContext : (sender as FrameworkElement)?.DataContext;
        if (contexto is not CollectionViewGroup grupo) return;
        var itens = grupo.Items.OfType<Selecionavel<Grupo>>().ToList();
        bool marcar = itens.Any(i => !i.Selecionado);
        foreach (var i in itens) i.Selecionado = marcar;
    }

    void AdicionarLocal_Click(object sender, RoutedEventArgs e)
    {
        var local = txtNovoLocal.Text.Trim();
        if (local.Length == 0) { txtNovoLocal.Focus(); return; }
        if (locaisEdicao.Any(l => string.Equals(l, local, StringComparison.CurrentCultureIgnoreCase)))
        { Erro("Esta posição já está na lista."); return; }

        locaisEdicao.Add(local);
        txtNovoLocal.Text = "";
        txtNovoLocal.Focus();
    }

    void NovoLocal_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AdicionarLocal_Click(sender, e);
        e.Handled = true;
    }

    void MoverLocal(int delta)
    {
        int i = lbLocais.SelectedIndex, j = i + delta;
        if (i < 0) { Erro("Selecione uma posição na lista."); return; }
        if (j < 0 || j >= locaisEdicao.Count) return;
        locaisEdicao.Move(i, j);
        lbLocais.SelectedIndex = j;
    }

    void SubirLocal_Click(object sender, RoutedEventArgs e) => MoverLocal(-1);
    void DescerLocal_Click(object sender, RoutedEventArgs e) => MoverLocal(1);

    void RemoverLocal_Click(object sender, RoutedEventArgs e)
    {
        int i = lbLocais.SelectedIndex;
        if (i < 0) { Erro("Selecione uma posição na lista."); return; }
        locaisEdicao.RemoveAt(i);
        if (locaisEdicao.Count > 0) lbLocais.SelectedIndex = Math.Min(i, locaisEdicao.Count - 1);
    }

    void NovoRod_Click(object sender, RoutedEventArgs e)
    {
        if (!PodeSair(fRod)) return;
        Reselecionar(lbRod, null);
        rodAtual = null;
        CarregarRod();
        txtRodNome.Focus();
    }

    void SalvarRod_Click(object sender, RoutedEventArgs e) => SalvarRod();

    /// <summary>Salva o formulário; devolve false se faltou algo (já avisando o usuário).</summary>
    bool SalvarRod()
    {
        var nome = txtRodNome.Text.Trim();
        if (nome.Length == 0) { Erro("Informe o nome da escala."); txtRodNome.Focus(); return false; }

        // Local digitado mas não adicionado: considera também.
        if (txtNovoLocal.Text.Trim().Length > 0) AdicionarLocal_Click(this, new RoutedEventArgs());
        if (locaisEdicao.Count == 0) { Erro("Adicione ao menos um local de atendimento."); txtNovoLocal.Focus(); return false; }

        var ids = opcoesGrupo.Where(o => o.Selecionado).Select(o => o.Item.Id).ToList();
        if (ids.Count == 0) { Erro("Marque ao menos um grupo para a escala."); return false; }

        var r = rodAtual;
        if (r == null)
        {
            r = new Rodizio();
            if (pdfDaCopia != null) r.Pdf = pdfDaCopia;   // cópia de outro rodízio: mantém a disposição do PDF
            dados.Rodizios.Add(r);
        }
        r.Nome = nome;
        r.TituloPdf = txtRodTituloPdf.Text.Trim();
        r.InicioCiclo = (dpRodInicio.SelectedDate ?? DateTime.Today).Date;
        r.Locais = locaisEdicao.ToList();
        r.GrupoIds = ids;

        if (!Persistir()) return false;
        fRod.MarcarSalvo();
        AtualizarResumos();
        bool novo = rodAtual == null;
        rodAtual = r;
        Reselecionar(lbRod, r);
        if (novo) CarregarRod();          // libera a aparência e a geração
        else { txtRodTitulo.Text = r.Nome; txtRodSub.Text = r.Quando; CarregarConfigPdf(); AtualizarResumoGerar(); }
        Avisar("Escala salva");
        return true;
    }

    void ExcluirRod_Click(object sender, RoutedEventArgs e)
    {
        if (rodAtual == null) return;
        if (!Confirmar($"Excluir a escala \"{rodAtual.Nome}\"?")) return;

        ignorarNavegacao = true;
        dados.Rodizios.Remove(rodAtual);
        lbRod.SelectedItem = null;
        ignorarNavegacao = false;
        rodAtual = null;
        CarregarRod();
        if (Persistir()) Avisar("Escala excluída");
    }

    // ───────────────────────── 5. Gerar PDF ─────────────────────────

    void Periodo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (cbPeriodo == null || dpIni == null || dpFim == null) return;   // durante a inicialização

        // Ao escolher trimestral/semestral/anual, já sugere o início do próximo período.
        if (ReferenceEquals(sender, cbPeriodo)) { AplicarPeriodo(); return; }

        if (MesesDoPeriodo() is int meses && dpIni.SelectedDate is DateTime ini)
            dpFim.SelectedDate = ini.AddMonths(meses).AddDays(-1);
        AtualizarResumoGerar();
    }

    /// <summary>Meses do período escolhido (3, 6 ou 12); null quando "Personalizado".</summary>
    int? MesesDoPeriodo() =>
        cbPeriodo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var m) && m > 0 ? m : null;

    /// <summary>
    /// Início do próximo período do calendário a partir de hoje: próximo trimestre (jan/abr/jul/out),
    /// próximo semestre (jan/jul) ou próximo ano (jan).
    /// </summary>
    static DateTime InicioProximoPeriodo(int meses, DateTime hoje)
    {
        int mesInicio = ((hoje.Month - 1) / meses + 1) * meses + 1;   // pode passar de 12 (vira o ano)
        return new DateTime(hoje.Year, 1, 1).AddMonths(mesInicio - 1);
    }

    /// <summary>Preenche as datas conforme o período escolhido (no "Personalizado" mantém as datas).</summary>
    void AplicarPeriodo()
    {
        if (cbPeriodo == null || dpIni == null || dpFim == null) return;
        if (MesesDoPeriodo() is int meses)
        {
            var ini = InicioProximoPeriodo(meses, DateTime.Today);
            dpIni.SelectedDate = ini;
            dpFim.SelectedDate = ini.AddMonths(meses).AddDays(-1);
        }
        else if (dpIni.SelectedDate == null)
        {
            dpIni.SelectedDate = DateTime.Today;
        }
        AtualizarResumoGerar();
    }

    void ResumoGerar_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        AtualizarResumoGerar();
    }

    /// <summary>Mostra as opções de disposição do PDF do rodízio selecionado.</summary>
    void CarregarConfigPdf()
    {
        if (cbFonteEscala == null || dados is null) return;
        var rod = rodAtual;
        var cfg = rod?.Pdf ?? new ConfigPdf();

        carregandoPdf = true;
        cbFonteEscala.SelectedItem = (float)Math.Round(cfg.FonteEscala);
        cbFonteNomes.SelectedItem = (float)Math.Round(cfg.FonteNomesCapa);
        cbFonteTel.SelectedItem = (float)Math.Round(cfg.FonteTelefoneCapa);
        cbTabelasLado.SelectedIndex = Math.Clamp(cfg.TabelasLadoALado, 1, 3) - 1;
        chkDiasLado.IsChecked = cfg.DiasLadoALado;
        chkEsticar.IsChecked = cfg.EsticarLinhas;

        // "Dias lado a lado" só faz sentido se algum evento do rodízio tiver mais de um dia por semana.
        bool variosDias = rod != null && rod.GrupoIds
            .Select(id => dados.Grupos.FirstOrDefault(g => g.Id == id))
            .Select(g => g == null ? null : dados.Servicos.FirstOrDefault(sv => sv.Id == g.ServicoId))
            .Any(sv => sv != null && sv.DiasSemana.Distinct().Count() > 1);
        chkDiasLado.IsEnabled = variosDias;
        chkDiasLado.ToolTip = variosDias ? null : "Nenhum evento desta escala tem mais de um dia por semana.";

        foreach (var c in new Control[] { cbFonteEscala, cbFonteNomes, cbFonteTel, cbTabelasLado, chkEsticar })
            c.IsEnabled = rod != null;
        carregandoPdf = false;
    }

    /// <summary>Guarda no rodízio as opções alteradas na tela.</summary>
    void ConfigPdf_Changed(object sender, RoutedEventArgs e)
    {
        if (carregandoPdf || rodAtual is not Rodizio rod) return;
        var cfg = rod.Pdf;
        if (cbFonteEscala.SelectedItem is float fe) cfg.FonteEscala = fe;
        if (cbFonteNomes.SelectedItem is float fn) cfg.FonteNomesCapa = fn;
        if (cbFonteTel.SelectedItem is float ft) cfg.FonteTelefoneCapa = ft;
        cfg.TabelasLadoALado = cbTabelasLado.SelectedIndex + 1;
        cfg.DiasLadoALado = chkDiasLado.IsChecked == true;
        cfg.EsticarLinhas = chkEsticar.IsChecked == true;
        Persistir();
    }

    void RestaurarPdf_Click(object sender, RoutedEventArgs e)
    {
        if (rodAtual is not Rodizio rod) return;
        rod.Pdf = new ConfigPdf();
        CarregarConfigPdf();
        if (Persistir()) Avisar("Disposição padrão restaurada");
    }

    /// <summary>Prévia rápida do que será gerado (ou do que falta para gerar).</summary>
    void AtualizarResumoGerar()
    {
        if (txtResultado == null || dpIni == null || dpFim == null || dados is null) return;
        AtualizarPendencias();

        void Mostrar(string texto, bool problema)
        {
            txtResultado.Text = texto;
            txtResumoIcone.Text = problema ? "" : "";
            var cor = (System.Windows.Media.Brush)FindResource(problema ? "Perigo" : "PrimariaEscura");
            txtResultado.Foreground = cor;
            txtResumoIcone.Foreground = cor;
            bdResumoGerar.Background = (System.Windows.Media.Brush)FindResource(problema ? "PerigoClaro" : "PrimariaClara");
        }

        if (dados.Rodizios.Count == 0) { Mostrar("Cadastre uma escala antes de gerar o PDF.", true); return; }
        if (rodAtual is not Rodizio rod) { Mostrar("Salve a escala para gerar o PDF.", true); return; }
        if (dpIni.SelectedDate is not DateTime ini || dpFim.SelectedDate is not DateTime fim)
        { Mostrar("Informe as datas do período.", true); return; }

        try
        {
            var r = RodizioEngine.Gerar(dados, rod, ini, fim);
            int datas = r.Blocos.Sum(b => b.Dias.Count);
            var texto = $"{Plural(r.Blocos.Count, "evento", "eventos")} e {Plural(datas, "data", "datas")} " +
                        $"de {ini:dd/MM/yyyy} a {fim:dd/MM/yyyy}.";
            if (r.Avisos.Count > 0) texto += $"\n{Plural(r.Avisos.Count, "aviso", "avisos")} — veja em \"Editar escala\".";
            Mostrar(texto, false);
        }
        catch (InvalidOperationException ex) { Mostrar(ex.Message, true); }
    }

    /// <summary>Calcula a escala do rodízio e período escolhidos (null se faltar algo).</summary>
    ResultadoRodizio? CalcularEscala()
    {
        // Alterações ainda não salvas no rodízio: salva antes, para o PDF sair como está na tela.
        if (fRod.Alterado && !SalvarRod()) return null;
        if (rodAtual is not Rodizio rod) { Erro("Salve a escala antes de gerar o PDF."); return null; }
        if (dpIni.SelectedDate is not DateTime ini || dpFim.SelectedDate is not DateTime fim)
        { Erro("Informe as datas inicial e final."); return null; }

        try { return RodizioEngine.Gerar(dados, rod, ini, fim); }
        catch (InvalidOperationException ex) { Erro(ex.Message); return null; }
    }

    /// <summary>Gera o PDF direto, sem a tela de edição.</summary>
    void GerarDireto_Click(object sender, RoutedEventArgs e)
    {
        if (CalcularEscala() is not ResultadoRodizio resultado) return;

        string caminho;
        Mouse.OverrideCursor = Cursors.Wait;
        try { caminho = ArquivoPdf.Salvar(resultado, dados.Config); }
        catch (Exception ex) { Mouse.OverrideCursor = null; Erro("Não foi possível gerar o PDF.\n\n" + ex.Message); return; }
        finally { Mouse.OverrideCursor = null; }

        RegistrarPdf(resultado);
        Avisar("PDF salvo em " + Path.GetFileName(Path.GetDirectoryName(caminho)) + ": " + Path.GetFileName(caminho));
        ArquivoPdf.Abrir(caminho);
    }

    /// <summary>Abre a escala para conferir e fazer trocas manuais antes de gerar o PDF.</summary>
    void Gerar_Click(object sender, RoutedEventArgs e)
    {
        if (CalcularEscala() is not ResultadoRodizio resultado) return;
        new PreviewWindow(this, dados, resultado).ShowDialog();
        AtualizarResumos();   // a tela de edição pode ter gerado o PDF (atualiza "Último PDF")
    }

    /// <summary>Guarda na escala o período do PDF gerado, para mostrar na lista.</summary>
    void RegistrarPdf(ResultadoRodizio resultado)
    {
        resultado.Rodizio.UltimoPdfInicio = resultado.Inicio;
        resultado.Rodizio.UltimoPdfFim = resultado.Fim;
        Persistir();
        AtualizarResumos();
    }

    void VerPendencias_Click(object sender, RoutedEventArgs e) => tabsRod.SelectedItem = tabRodVerif;

    // ───────────────────────── Configurações ─────────────────────────

    void CarregarConfig()
    {
        txtIgreja.Text = dados.Config.NomeIgreja;
        MostrarPastaPdf();
        MostrarLogo();
        txtPastaDados.Text = "Os dados ficam neste computador, em:\n" + DataStore.Pasta +
                             "\n\nUma cópia automática é feita a cada dia de uso (as últimas 30 ficam na pasta Backups). " +
                             "Para guardar em outro lugar ou levar a outro computador, use Exportar backup.";
        fConfig.MarcarSalvo();
    }

    void MostrarLogo()
    {
        imgLogo.Source = null;
        txtSemLogo.Visibility = Visibility.Visible;
        var caminho = dados.Config.CaminhoLogo;
        if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho)) return;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // não trava o arquivo
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(caminho);
            bmp.EndInit();
            imgLogo.Source = bmp;
            txtSemLogo.Visibility = Visibility.Collapsed;
        }
        catch { /* imagem inválida: mantém "Sem logotipo" */ }
    }

    void EscolherLogo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Escolher logotipo",
            Filter = "Imagens (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            Directory.CreateDirectory(DataStore.Pasta);
            var destino = Path.Combine(DataStore.Pasta, "logo" + Path.GetExtension(dlg.FileName).ToLowerInvariant());
            File.Copy(dlg.FileName, destino, true);
            dados.Config.CaminhoLogo = destino;
            if (Persistir()) Avisar("Logotipo atualizado");
            MostrarLogo();
        }
        catch (Exception ex) { Erro("Não foi possível usar a imagem: " + ex.Message); }
    }

    void RemoverLogo_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(dados.Config.CaminhoLogo)) return;
        dados.Config.CaminhoLogo = "";
        if (Persistir()) Avisar("Logotipo removido");
        MostrarLogo();
    }

    void SalvarConfig_Click(object sender, RoutedEventArgs e) => SalvarConfig();

    bool SalvarConfig()
    {
        dados.Config.NomeIgreja = txtIgreja.Text.Trim();
        if (!Persistir()) return false;
        fConfig.MarcarSalvo();
        Avisar("Configurações salvas");
        return true;
    }

    void MostrarPastaPdf()
    {
        var pasta = DataStore.PastaPdf(dados.Config);
        bool padrao = string.IsNullOrWhiteSpace(dados.Config.PastaPdf) || pasta != dados.Config.PastaPdf;
        txtPastaPdf.Text = padrao ? $"{pasta}  (Downloads — padrão)" : pasta;
        txtPastaPdf.ToolTip = pasta;
    }

    void EscolherPastaPdf_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Escolha a pasta onde os PDFs serão salvos",
            InitialDirectory = DataStore.PastaPdf(dados.Config)
        };
        if (dlg.ShowDialog(this) != true) return;

        dados.Config.PastaPdf = dlg.FolderName;
        if (Persistir()) Avisar("Pasta dos PDFs alterada");
        MostrarPastaPdf();
    }

    void PastaPdfPadrao_Click(object sender, RoutedEventArgs e)
    {
        dados.Config.PastaPdf = "";
        if (Persistir()) Avisar("Os PDFs serão salvos em Downloads");
        MostrarPastaPdf();
    }

    void AbrirPastaPdf_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var pasta = DataStore.PastaPdf(dados.Config);
            Directory.CreateDirectory(pasta);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{pasta}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Erro("Não foi possível abrir a pasta: " + ex.Message); }
    }

    void AbrirPasta_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataStore.Pasta);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataStore.Pasta}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Erro("Não foi possível abrir a pasta: " + ex.Message); }
    }

    // ───────────────────────── Navegação auxiliar ─────────────────────────

    /// <summary>Vai para uma tela e, se pedido, abre um item da lista dela (respeitando alterações não salvas).</summary>
    void IrPara(TabItem aba, ListBox? lista = null, object? item = null)
    {
        tabs.SelectedItem = aba;
        if (lista != null && item != null && tabs.SelectedItem == aba)
            lista.SelectedItem = item;
    }

    // ───────────────────────── Início ─────────────────────────

    void AtualizarInicio()
    {
        if (dados is null || spPassos == null) return;

        txtInicioSub.Text = string.IsNullOrWhiteSpace(dados.Config.NomeIgreja)
            ? "Resumo do cadastro e os passos para montar as escalas."
            : $"{dados.Config.NomeIgreja} — resumo do cadastro e os passos para montar as escalas.";

        // Números (clicáveis)
        ugNumeros.Children.Clear();
        void Numero(int n, string rotulo, string icone, TabItem aba)
        {
            var cartao = new Border
            {
                Style = (Style)FindResource("CartaoBorda"),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 12, 0),
                Cursor = Cursors.Hand,
                ToolTip = $"Abrir {rotulo.ToLower(Util.Pt)}"
            };
            var conteudo = new DockPanel();
            var ic = new TextBlock
            {
                Text = icone, FontFamily = (System.Windows.Media.FontFamily)FindResource("Icones"), FontSize = 18,
                Foreground = (System.Windows.Media.Brush)FindResource("Primaria"), VerticalAlignment = VerticalAlignment.Top
            };
            DockPanel.SetDock(ic, Dock.Right);
            conteudo.Children.Add(ic);
            var textos = new StackPanel();
            textos.Children.Add(new TextBlock { Text = n.ToString(), FontSize = 26, FontWeight = FontWeights.SemiBold });
            textos.Children.Add(new TextBlock { Text = rotulo, FontSize = 12.5, Foreground = (System.Windows.Media.Brush)FindResource("TextoSuave") });
            conteudo.Children.Add(textos);
            cartao.Child = conteudo;
            cartao.MouseLeftButtonUp += (_, _) => IrPara(aba);
            ugNumeros.Children.Add(cartao);
        }
        Numero(dados.Cargos.Count, "Cargos", "\uE779", tabCargos);
        Numero(dados.Colaboradores.Count, "Colaboradores", "\uE716", tabColab);
        Numero(dados.Servicos.Count, "Eventos", "\uE787", tabServ);
        Numero(dados.Grupos.Count, "Grupos", "\uE902", tabGrupo);
        Numero(dados.Rodizios.Count, "Escalas", "\uE749", tabRod);

        // Passos
        var passos = new (string Titulo, string Descricao, bool Feito, TabItem Aba)[]
        {
            ("Informe os dados da organização", "Nome e logotipo que aparecem na capa do PDF.",
                !string.IsNullOrWhiteSpace(dados.Config.NomeIgreja), tabConfig),
            ("Cadastre os cargos", "Servem para filtrar quem entra em cada grupo.",
                dados.Cargos.Count > 0, tabCargos),
            ("Cadastre os colaboradores", "Nome, telefone e cargos de cada pessoa.",
                dados.Colaboradores.Count > 0, tabColab),
            ("Cadastre os eventos", "Dias da semana, frequência e horário de cada um.",
                dados.Servicos.Count > 0, tabServ),
            ("Monte os grupos", "Escolha o evento, o cargo e inclua os colaboradores com as exceções de cada um.",
                dados.Grupos.Any(g => g.Membros.Count > 0), tabGrupo),
            ("Crie a escala", "Em Escalas: grupos que participam e posições.",
                dados.Rodizios.Any(r => r.Locais.Count > 0 && r.GrupoIds.Count > 0), tabRod),
        };
        int feitos = passos.Count(p => p.Feito);
        txtPassosProgresso.Text = feitos == passos.Length ? "Tudo pronto!" : $"{feitos} de {passos.Length} concluídos";

        spPassos.Children.Clear();
        int proximo = Array.FindIndex(passos, p => !p.Feito);
        for (int i = 0; i <= passos.Length; i++)
        {
            bool final = i == passos.Length;
            var (titulo, descricao, feito, aba) = final
                ? ("Gere o PDF da escala", "Em Escalas: escolha o período, confira e gere o livreto.", false, tabRod)
                : passos[i];
            bool destaque = final ? proximo < 0 : i == proximo;

            var linha = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var circulo = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 2, 14, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Background = feito ? (System.Windows.Media.Brush)FindResource("Sucesso")
                           : destaque ? (System.Windows.Media.Brush)FindResource("Primaria") : System.Windows.Media.Brushes.White,
                BorderBrush = (System.Windows.Media.Brush)FindResource(feito ? "Sucesso" : destaque ? "Primaria" : "Borda"),
                BorderThickness = new Thickness(1.5),
                Child = new TextBlock
                {
                    Text = feito ? "\uE73E" : (i + 1).ToString(),
                    FontFamily = feito ? (System.Windows.Media.FontFamily)FindResource("Icones") : new System.Windows.Media.FontFamily("Segoe UI"),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = feito || destaque ? System.Windows.Media.Brushes.White : (System.Windows.Media.Brush)FindResource("TextoSuave"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(circulo, Dock.Left);
            linha.Children.Add(circulo);

            var botao = new Button
            {
                Content = final ? "Gerar PDF" : feito ? "Abrir" : "Começar",
                Style = (Style)FindResource(destaque ? "BotaoPrimario" : "BotaoSecundario"),
                Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, FontSize = 13
            };
            var destino = aba;
            botao.Click += (_, _) => IrPara(destino);
            DockPanel.SetDock(botao, Dock.Right);
            linha.Children.Add(botao);

            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            textos.Children.Add(new TextBlock
            {
                Text = titulo, FontWeight = FontWeights.SemiBold, FontSize = 14.5,
                Foreground = (System.Windows.Media.Brush)FindResource(feito ? "TextoSuave" : "Texto")
            });
            textos.Children.Add(new TextBlock
            {
                Text = descricao, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)FindResource("TextoSuave")
            });
            linha.Children.Add(textos);
            spPassos.Children.Add(linha);
        }
    }

    // ───────────────────────── Verificação antes de gerar ─────────────────────────

    /// <summary>Item da verificação: o problema, o que fazer e para onde ir (tela e item).</summary>
    record Pendencia(bool Grave, string Texto, string Orientacao, Action Ir);

    List<Pendencia> CalcularPendencias(Rodizio? rod, bool incluirGerais = true)
    {
        var lista = new List<Pendencia>();
        if (dados.Rodizios.Count == 0)
        {
            lista.Add(new(true, "Nenhuma escala cadastrada.",
                "Informe o nome, marque os grupos, adicione as posições e clique em Salvar.", () => IrPara(tabRod)));
            return lista;
        }
        if (rod == null) return lista;

        Action abrirRod = () => { IrPara(tabRod, lbRod, rod); tabsRod.SelectedItem = tabRodDados; };
        if (rod.Locais.Count == 0)
            lista.Add(new(true, $"A escala \"{rod.Nome}\" não tem posições.",
                $"Escala \"{rod.Nome}\": em \"Posições\", digite cada posição, clique em Adicionar e salve.", abrirRod));
        if (rod.GrupoIds.Count == 0)
            lista.Add(new(true, $"A escala \"{rod.Nome}\" não tem grupos.",
                $"Escala \"{rod.Nome}\": marque os grupos em \"Grupos que participam\" e salve.", abrirRod));

        var grupos = rod.GrupoIds.Select(id => dados.Grupos.FirstOrDefault(x => x.Id == id)).OfType<Grupo>().ToList();
        foreach (var g in grupos)
        {
            var grupo = g;
            Action abrirGrupo = () => IrPara(tabGrupo, lbGrupo, grupo);
            var servico = dados.Servicos.FirstOrDefault(s => s.Id == g.ServicoId);
            var membros = g.IdsColaboradores.Select(id => dados.Colaboradores.FirstOrDefault(c => c.Id == id)).OfType<Colaborador>().ToList();

            if (servico == null)
                lista.Add(new(true, $"O grupo \"{g.Nome}\" está sem evento.",
                    $"Grupo \"{g.Nome}\": clique em \"Alterar dados\", escolha o evento e salve o grupo.", abrirGrupo));
            if (membros.Count == 0)
                lista.Add(new(true, $"O grupo \"{g.Nome}\" não tem colaboradores.",
                    $"Grupo \"{g.Nome}\": busque os colaboradores à esquerda, inclua cada um e clique em \"Salvar grupo\".", abrirGrupo));
            else if (rod.Locais.Count > 0 && membros.Count < rod.Locais.Count)
                lista.Add(new(false,
                    $"O grupo \"{g.Nome}\" tem {membros.Count} pessoa(s) para {rod.Locais.Count} posições: as últimas posições da lista ficarão vagas.",
                    $"Grupo \"{g.Nome}\": inclua mais colaboradores e salve, ou deixe por último na escala as posições que podem ficar vagas.", abrirGrupo));

            if (g.CargoId is Guid cid && dados.Cargos.FirstOrDefault(c => c.Id == cid) is Cargo cargo)
            {
                var semCargo = membros.Where(c => !c.CargoIds.Contains(cid)).Select(c => c.Nome).ToList();
                if (semCargo.Count > 0)
                    lista.Add(new(false,
                        $"No grupo \"{g.Nome}\", {string.Join(", ", semCargo)} não {(semCargo.Count == 1 ? "tem" : "têm")} mais o cargo {cargo.Nome}.",
                        $"Grupo \"{g.Nome}\": remova quem não deve mais participar, ou marque de novo o cargo {cargo.Nome} no cadastro do colaborador.",
                        abrirGrupo));
            }
        }

        if (!incluirGerais) return lista;
        if (string.IsNullOrWhiteSpace(dados.Config.NomeIgreja))
            lista.Add(new(false, "A capa sairá sem o nome da organização.",
                "Configurações: preencha o nome da organização e clique em Salvar.", () => IrPara(tabConfig)));
        if (string.IsNullOrWhiteSpace(dados.Config.CaminhoLogo) || !File.Exists(dados.Config.CaminhoLogo))
            lista.Add(new(false, "A capa sairá sem o logotipo da organização.",
                "Configurações: clique em \"Escolher imagem…\" e selecione o logotipo (PNG ou JPG).", () => IrPara(tabConfig)));
        return lista;
    }

    void AtualizarPendencias()
    {
        if (dados is null || spPendencias == null) return;
        spPendencias.Children.Clear();
        var pendencias = CalcularPendencias(rodAtual)
            .OrderByDescending(p => p.Grave).ToList();

        txtAbaVerif.Text = pendencias.Count > 0 ? $"Verificação ({pendencias.Count})" : "Verificação";
        txtLinkPendencias.Visibility = pendencias.Count > 0 && rodAtual != null ? Visibility.Visible : Visibility.Collapsed;
        runPendencias.Text = pendencias.Count == 1 ? "1 item para conferir antes de gerar" : $"{pendencias.Count} itens para conferir antes de gerar";

        var corTexto = (System.Windows.Media.Brush)FindResource("Texto");
        var icones = (System.Windows.Media.FontFamily)FindResource("Icones");

        if (pendencias.Count == 0)
        {
            var ok = new StackPanel { Orientation = Orientation.Horizontal };
            ok.Children.Add(new TextBlock
            {
                Text = "\uE73E", FontFamily = icones,
                Foreground = (System.Windows.Media.Brush)FindResource("Sucesso"), Margin = new Thickness(0, 3, 10, 0)
            });
            ok.Children.Add(new TextBlock { Text = "Tudo certo para gerar.", FontWeight = FontWeights.SemiBold,
                                            Foreground = (System.Windows.Media.Brush)FindResource("Sucesso") });
            spPendencias.Children.Add(ok);
            return;
        }

        foreach (var p in pendencias)
        {
            // Ícone | texto (ocupa o espaço) | botão
            var linha = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icone = new TextBlock
            {
                Text = p.Grave ? "\uE783" : "\uE7BA", FontFamily = icones,
                Foreground = p.Grave ? (System.Windows.Media.Brush)FindResource("Perigo")
                                     : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0x5B, 0x00)),
                Margin = new Thickness(0, 3, 10, 0), VerticalAlignment = VerticalAlignment.Top
            };
            var texto = new TextBlock
            {
                Text = p.Texto, TextWrapping = TextWrapping.Wrap, Foreground = corTexto,
                VerticalAlignment = VerticalAlignment.Center, FontWeight = p.Grave ? FontWeights.SemiBold : FontWeights.Normal
            };
            var botao = new Button
            {
                Content = "Corrigir", Style = (Style)FindResource("BotaoSecundario"),
                Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(12, 0, 0, 0), FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = p.Orientacao
            };
            var pendencia = p;
            botao.Click += (_, _) =>
            {
                pendencia.Ir();
                Orientar(pendencia.Orientacao);
            };

            Grid.SetColumn(texto, 1);
            Grid.SetColumn(botao, 2);
            linha.Children.Add(icone);
            linha.Children.Add(texto);
            linha.Children.Add(botao);
            spPendencias.Children.Add(linha);
        }
    }

    // ───────────────────────── Duplicar ─────────────────────────

    ConfigPdf? pdfDaCopia;   // disposição do PDF a herdar ao salvar um rodízio duplicado

    /// <summary>Cria e salva uma cópia do grupo (dados, colaboradores e exceções) e abre para ajustar o nome.</summary>
    void DuplicarGrupo_Click(object sender, RoutedEventArgs e)
    {
        if (grupoAtual == null || !PodeSair(fGrupo)) return;
        var o = grupoAtual;
        var copia = new Grupo
        {
            Nome = o.Nome + " (cópia)",
            ServicoId = o.ServicoId,
            CargoId = o.CargoId,
            DiasSemana = o.DiasSemana.ToList(),
            Membros = o.Membros.Select(m => new MembroGrupo
            {
                ColaboradorId = m.ColaboradorId,
                Excecoes = m.Excecoes.Select(x => new Excecao { Dia = x.Dia, Semana = x.Semana }).ToList()
            }).ToList()
        };
        dados.Grupos.Add(copia);
        if (!Persistir()) return;
        AtualizarResumos();

        lbGrupo.SelectedItem = copia;      // abre a cópia (o nome ganha uma letra: "— B")
        Avisar($"Cópia criada: {copia.Nome}");
    }

    void DuplicarRod_Click(object sender, RoutedEventArgs e)
    {
        if (rodAtual == null || !PodeSair(fRod)) return;
        var origem = rodAtual;

        Reselecionar(lbRod, null);
        rodAtual = null;
        CarregarRod();     // formulário vazio de rodízio novo

        txtRodNome.Text = origem.Nome + " (cópia)";
        txtRodTituloPdf.Text = origem.TituloPdf;
        dpRodInicio.SelectedDate = origem.InicioCiclo;
        foreach (var l in origem.Locais) locaisEdicao.Add(l);
        foreach (var op in opcoesGrupo) op.Selecionado = origem.GrupoIds.Contains(op.Item.Id);
        MostrarGruposRod();
        var o = origem.Pdf;
        pdfDaCopia = new ConfigPdf
        {
            FonteEscala = o.FonteEscala, TabelasLadoALado = o.TabelasLadoALado, DiasLadoALado = o.DiasLadoALado,
            EsticarLinhas = o.EsticarLinhas, FonteNomesCapa = o.FonteNomesCapa, FonteTelefoneCapa = o.FonteTelefoneCapa
        };

        txtRodTitulo.Text = $"Nova escala (cópia de {origem.Nome})";
        txtRodNome.Focus();
        txtRodNome.SelectAll();
        Avisar("Cópia criada: ajuste o nome e salve");
    }

    // ───────────────────────── Backup ─────────────────────────

    void ExportarBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Exportar backup",
            Filter = "Backup do Gerador de Escalas (*.zip)|*.zip",
            FileName = $"GeradorEscalas_backup_{DateTime.Today:yyyy-MM-dd}.zip",
            DefaultExt = ".zip",
            InitialDirectory = DataStore.PastaPdf(dados.Config)
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            DataStore.Exportar(dados, dlg.FileName);
            Avisar("Backup exportado: " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) { Erro("Não foi possível exportar o backup.\n\n" + ex.Message); }
    }

    void ImportarBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Importar backup",
            Filter = "Backup do Gerador de Escalas (*.zip;*.json)|*.zip;*.json",
            InitialDirectory = Directory.Exists(DataStore.PastaBackups) ? DataStore.PastaBackups : DataStore.PastaPdf(dados.Config)
        };
        if (dlg.ShowDialog(this) != true) return;

        if (!Confirmar("Importar este backup vai SUBSTITUIR todos os dados atuais (cargos, colaboradores, eventos, grupos, " +
                       "escalas e configurações).\n\nOs dados atuais serão guardados antes na pasta de backups, e o programa " +
                       "será reiniciado em seguida.\n\nDeseja continuar?")) return;

        try { DataStore.Importar(dlg.FileName); }
        catch (Exception ex)
        {
            Erro("Não foi possível importar este arquivo. Verifique se é um backup do Gerador de Escalas.\n\n" + ex.Message);
            return;
        }

        // Reinicia para carregar os dados importados (sem perguntar sobre alterações da tela atual).
        ignorarNavegacao = true;
        try
        {
            if (Environment.ProcessPath is string exe)
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch { /* se não conseguir reabrir, o usuário abre manualmente */ }
        Application.Current.Shutdown();
    }

}
