using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace GeradorEscalas.Models;

public static class Util
{
    public static readonly CultureInfo Pt = new("pt-BR");

    public static string NomeDia(DayOfWeek dia)
    {
        var nome = Pt.DateTimeFormat.GetDayName(dia);
        return char.ToUpper(nome[0], Pt) + nome[1..];
    }

    public static readonly (int Valor, string Nome)[] Semanas =
    {
        (0, "Toda semana"), (1, "1ª do mês"), (2, "2ª do mês"),
        (3, "3ª do mês"), (4, "4ª do mês"), (5, "Última do mês")
    };

    /// <summary>Vários dias: "Terça-feira e Quinta-feira", "1º sábado e 1º domingo"...</summary>
    public static string DescricaoDia(IEnumerable<DayOfWeek> dias, int semana)
    {
        var l = dias.Distinct().OrderBy(d => ((int)d + 6) % 7).Select(d => DescricaoDia(d, semana)).ToList();
        if (l.Count == 0) return "";
        if (l.Count == 1) return l[0];
        return string.Join(", ", l.Take(l.Count - 1)) + " e " + l[^1];
    }

    /// <summary>"Terça-feira" (toda semana), "2ª terça-feira", "Último domingo"...</summary>
    public static string DescricaoDia(DayOfWeek dia, int semana)
    {
        var nome = NomeDia(dia);
        if (semana < 1) return nome;
        bool fem = dia != DayOfWeek.Saturday && dia != DayOfWeek.Sunday;
        var ord = semana >= 5 ? (fem ? "Última" : "Último") : (fem ? $"{semana}ª" : $"{semana}º");
        return $"{ord} {nome.ToLower(Pt)}";
    }

    /// <summary>Qual ocorrência daquele dia da semana no mês (1ª a 5ª).</summary>
    public static int OcorrenciaNoMes(DateTime d) => (d.Day - 1) / 7 + 1;

    /// <summary>É a última ocorrência daquele dia da semana no mês?</summary>
    public static bool EhUltimaNoMes(DateTime d) => d.AddDays(7).Month != d.Month;
}

/// <summary>Cargo/função na organização (ex.: Diácono, Cooperador). Um colaborador pode ter vários.</summary>
public class Cargo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";

    /// <summary>Texto auxiliar para as listas da tela (não é salvo).</summary>
    [JsonIgnore]
    public string Resumo { get; set; } = "";
}

public class Colaborador
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";
    public string Telefone { get; set; } = "";

    /// <summary>Cargos do colaborador (pode ter mais de um).</summary>
    public List<Guid> CargoIds { get; set; } = new();

    /// <summary>Somente leitura de arquivos antigos, que guardavam um único cargo em texto.</summary>
    [JsonPropertyName("Cargo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CargoLegado { get; set; }

    /// <summary>Linha de apoio nas listas da tela: "Cargos • Telefone" (não é salva).</summary>
    [JsonIgnore]
    public string Detalhe { get; set; } = "";

    // ── Só para a lista da tela (não são salvos) ──
    [JsonIgnore] public string GrupoCargo { get; set; } = "";     // seção da lista: "DIÁCONO" ou "DIÁCONO • PORTEIRO"
    [JsonIgnore] public string OrdemCargo { get; set; } = "";     // "Sem cargo" por último
    [JsonIgnore] public string TelefoneLista => string.IsNullOrWhiteSpace(Telefone) ? "Sem telefone" : Telefone;
}

/// <summary>Culto/evento da organização que acontece em um dia fixo da semana.</summary>
public class Servico
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";
    /// <summary>Dias da semana em que o evento acontece (um ou mais).</summary>
    public List<DayOfWeek> DiasSemana { get; set; } = new();

    /// <summary>Somente leitura de arquivos antigos, que guardavam um único dia.</summary>
    [JsonPropertyName("DiaSemana")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DayOfWeek? DiaSemanaLegado
    {
        get => null;
        set { if (value.HasValue && DiasSemana.Count == 0) DiasSemana.Add(value.Value); }
    }

    /// <summary>0 = toda semana; 1 a 4 = 1ª a 4ª ocorrência no mês; 5 = última do mês.</summary>
    public int SemanaDoMes { get; set; } = 0;
    public TimeSpan Horario { get; set; } = new(19, 0, 0);

    [JsonIgnore]
    public string DescricaoDias => Util.DescricaoDia(DiasSemana, SemanaDoMes);

    [JsonIgnore]
    public string Resumo => $"{DescricaoDias} • {Horario:hh\\:mm}";

    [JsonIgnore]
    public string Descricao => $"{Nome} — {DescricaoDias} {Horario:hh\\:mm}";
}

/// <summary>Grupo de colaboradores que atende SEMPRE um único evento.</summary>
public class Grupo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";
    public Guid ServicoId { get; set; }

    /// <summary>Cargo dos colaboradores deste grupo (a busca de colaboradores filtra por ele). Null = qualquer.</summary>
    public Guid? CargoId { get; set; }

    /// <summary>Colaboradores do grupo, cada um com as suas exceções de dias.</summary>
    public List<MembroGrupo> Membros { get; set; } = new();

    /// <summary>Somente leitura de arquivos antigos, que guardavam só a lista de colaboradores.</summary>
    [JsonPropertyName("ColaboradorIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Guid>? ColaboradorIdsLegado
    {
        get => null;
        set
        {
            if (value != null && Membros.Count == 0)
                Membros.AddRange(value.Select(id => new MembroGrupo { ColaboradorId = id }));
        }
    }

    [JsonIgnore]
    public IEnumerable<Guid> IdsColaboradores => Membros.Select(m => m.ColaboradorId);

    /// <summary>
    /// Dias da semana em que este grupo atende (para eventos com mais de um dia).
    /// Vazio = atende todos os dias do evento.
    /// </summary>
    public List<DayOfWeek> DiasSemana { get; set; } = new();

    public bool AtendeDia(DayOfWeek dia) => DiasSemana.Count == 0 || DiasSemana.Contains(dia);

    /// <summary>Nome sem o evento (ex.: "Diácono • Domingo — A"), para a lista separada por evento (não é salvo).</summary>
    [JsonIgnore]
    public string NomeCurto { get; set; } = "";

    // ── Só para a lista da tela (não são salvos) ──
    [JsonIgnore] public string Ordem { get; set; } = "";          // dia da semana • cargo • nome
    [JsonIgnore] public string Previa { get; set; } = "";
    [JsonIgnore] public string Nomes { get; set; } = "";          // "Cícero, Heleno, Ismael, ..." (só os nomes)         // "Cícero, Ismael, Heleno +2 · em: Porteiros"
    [JsonIgnore] public int Quantidade { get; set; }
    [JsonIgnore] public bool Vazio { get; set; }
    [JsonIgnore] public bool TemExcecao { get; set; }
    [JsonIgnore] public bool ForaDeRodizio { get; set; }

    /// <summary>Evento do grupo, para separar a lista da tela por evento (não é salvo).</summary>
    [JsonIgnore]
    public string NomeServico { get; set; } = "";

    /// <summary>Texto auxiliar para as listas da tela (não é salvo).</summary>
    [JsonIgnore]
    public string Resumo { get; set; } = "";
}

/// <summary>
/// Nome automático dos grupos: EVENTO • CARGO • DIA(S). Os dias só entram quando restringem o grupo
/// (ou quando o evento tem um dia só). Grupos com o mesmo nome ganham uma letra: "— A", "— B"...
/// </summary>
public static class NomeGrupo
{
    public static (string Completo, string Curto) Montar(Servico? servico, Cargo? cargo, IEnumerable<DayOfWeek> diasDoGrupo)
    {
        var marcados = diasDoGrupo.Distinct().ToList();
        string dias = "";
        if (servico != null)
        {
            var efetivos = servico.DiasSemana.Distinct().Where(d => marcados.Count == 0 || marcados.Contains(d)).ToList();
            bool restringe = efetivos.Count < servico.DiasSemana.Distinct().Count();
            if (restringe || servico.DiasSemana.Distinct().Count() == 1)
                dias = Util.DescricaoDia(efetivos, servico.SemanaDoMes);
        }
        var partesCurtas = new[] { cargo?.Nome ?? "", dias }.Where(t => t.Length > 0).ToList();
        var curto = partesCurtas.Count == 0 ? "Todos os colaboradores" : string.Join(" • ", partesCurtas);
        var completo = string.Join(" • ", new[] { servico?.Nome ?? "Sem evento" }.Concat(partesCurtas));
        return (completo, curto);
    }

    /// <summary>Recalcula o nome de todos os grupos (chamar depois de qualquer alteração de grupo, evento ou cargo).</summary>
    public static void Atualizar(Dados dados)
    {
        var nomes = dados.Grupos.Select(g => (Grupo: g, Nome: Montar(
            dados.Servicos.FirstOrDefault(s => s.Id == g.ServicoId),
            g.CargoId is Guid id ? dados.Cargos.FirstOrDefault(c => c.Id == id) : null,
            g.DiasSemana))).ToList();

        // Mesmo nome em mais de um grupo (ex.: grupos que se revezam): A, B, C... na ordem de criação.
        foreach (var repetidos in nomes.GroupBy(x => x.Nome.Completo))
        {
            var lista = repetidos.ToList();
            for (int i = 0; i < lista.Count; i++)
            {
                var sufixo = lista.Count > 1 ? $" — {Letra(i)}" : "";
                lista[i].Grupo.Nome = lista[i].Nome.Completo + sufixo;
                lista[i].Grupo.NomeCurto = lista[i].Nome.Curto + sufixo;
            }
        }
    }

    static string Letra(int i) => i < 26 ? ((char)('A' + i)).ToString() : (i + 1).ToString();
}

/// <summary>Colaborador dentro de um grupo, com os dias em que excepcionalmente não pode atender.</summary>
public class MembroGrupo
{
    public Guid ColaboradorId { get; set; }
    public List<Excecao> Excecoes { get; set; } = new();

    public bool PodeEm(DateTime data) => !Excecoes.Any(e => e.Aplica(data));
}

/// <summary>
/// Exceção de disponibilidade: o colaborador não atende naquele dia da semana, em todas as semanas
/// (Semana = 0) ou só numa ocorrência do mês (1ª a 4ª; 5 = última). Ex.: "1º domingo".
/// </summary>
public class Excecao
{
    public DayOfWeek Dia { get; set; }
    public int Semana { get; set; }

    public bool Aplica(DateTime d) =>
        d.DayOfWeek == Dia &&
        (Semana < 1 || (Semana >= 5 ? Util.EhUltimaNoMes(d) : Util.OcorrenciaNoMes(d) == Semana));

    [JsonIgnore]
    public string Descricao
    {
        get
        {
            if (Semana >= 1) return Util.DescricaoDia(Dia, Semana);
            bool fem = Dia != DayOfWeek.Saturday && Dia != DayOfWeek.Sunday;
            return $"{(fem ? "Toda" : "Todo")} {Util.NomeDia(Dia).ToLower(Util.Pt)}";
        }
    }
}

public class Rodizio
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";

    /// <summary>Título exibido na capa do PDF. Se vazio, usa o Nome.</summary>
    public string TituloPdf { get; set; } = "";

    [JsonIgnore]
    public string TituloExibicao => string.IsNullOrWhiteSpace(TituloPdf) ? Nome : TituloPdf.Trim();

    public List<Guid> GrupoIds { get; set; } = new();

    /// <summary>Locais de atendimento (ex.: Estacionamento, Entrada principal...).</summary>
    public List<string> Locais { get; set; } = new();

    /// <summary>
    /// Data de início do ciclo. O revezamento é contado a partir dela, então
    /// gerar trimestres seguidos mantém a sequência sem repetir/pular ninguém.
    /// </summary>
    public DateTime InicioCiclo { get; set; } = DateTime.Today;

    /// <summary>Disposição e fontes do PDF deste rodízio.</summary>
    public ConfigPdf Pdf { get; set; } = new();

    /// <summary>Período do último PDF gerado desta escala (para lembrar o que já foi feito).</summary>
    public DateTime? UltimoPdfInicio { get; set; }
    public DateTime? UltimoPdfFim { get; set; }

    /// <summary>Texto auxiliar para as listas da tela (não é salvo).</summary>
    [JsonIgnore]
    public string Resumo { get; set; } = "";

    // ── Só para a lista da tela (não são salvos) ──
    [JsonIgnore] public string Quando { get; set; } = "";        // "CULTO DE DOMINGO • Domingo 19:30"
    [JsonIgnore] public string UltimoPdf { get; set; } = "";     // "Último PDF: 01/2027 a 12/2027"
    [JsonIgnore] public string Ordem { get; set; } = "";         // dia da semana • nome
    [JsonIgnore] public bool TemErro { get; set; }
    [JsonIgnore] public bool TemAviso { get; set; }
    [JsonIgnore] public string TextoPendencia { get; set; } = "";
}

/// <summary>Opções de disposição do PDF (valores padrão = os que funcionam bem em livreto).</summary>
public class ConfigPdf
{
    public float FonteEscala { get; set; } = 14;
    public int TabelasLadoALado { get; set; } = 1;
    public bool DiasLadoALado { get; set; } = false;
    public bool EsticarLinhas { get; set; } = true;
    public float FonteNomesCapa { get; set; } = 12;
    public float FonteTelefoneCapa { get; set; } = 15;
}

public class Configuracao
{
    public string NomeIgreja { get; set; } = "";
    public string CaminhoLogo { get; set; } = "";

    /// <summary>Pasta onde os PDFs são salvos. Vazio = pasta Downloads do usuário.</summary>
    public string PastaPdf { get; set; } = "";
}

public class Dados
{
    public ObservableCollection<Cargo> Cargos { get; set; } = new();
    public ObservableCollection<Colaborador> Colaboradores { get; set; } = new();
    public ObservableCollection<Servico> Servicos { get; set; } = new();
    public ObservableCollection<Grupo> Grupos { get; set; } = new();
    public ObservableCollection<Rodizio> Rodizios { get; set; } = new();
    public Configuracao Config { get; set; } = new();
}
