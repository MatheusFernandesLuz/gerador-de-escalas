using GeradorEscalas.Models;

namespace GeradorEscalas.Services;

public class Posto
{
    public string Local { get; set; } = "";
    public Colaborador? Pessoa { get; set; }   // null = ninguém escalado neste local
    public string? Nome => Pessoa?.Nome;
}

public class DiaEscala
{
    public DateTime Data { get; set; }
    public Grupo Grupo { get; set; } = null!;
    public List<Posto> Postos { get; set; } = new();
}

public class BlocoServico
{
    public Servico Servico { get; set; } = null!;

    /// <summary>
    /// Dias da semana em que os grupos deste rodízio realmente atendem o evento (pode ser só parte
    /// dos dias do evento, quando os grupos são de dias específicos). Ordem: segunda a domingo.
    /// </summary>
    public List<DayOfWeek> DiasAtendidos { get; set; } = new();

    public string DescricaoDias => Util.DescricaoDia(DiasAtendidos.Count > 0 ? DiasAtendidos : Servico.DiasSemana,
                                                     Servico.SemanaDoMes);
    public List<Colaborador> Colaboradores { get; set; } = new();
    public List<DiaEscala> Dias { get; set; } = new();
}

public class ResultadoRodizio
{
    public Rodizio Rodizio { get; set; } = null!;
    public DateTime Inicio { get; set; }
    public DateTime Fim { get; set; }
    public List<string> Locais { get; set; } = new();
    public List<BlocoServico> Blocos { get; set; } = new();
    public List<string> Avisos { get; set; } = new();
}

/// <summary>
/// Regras do revezamento:
///  1. Os grupos do mesmo evento se alternam culto a culto (grupo 1, grupo 2, grupo 1, ...).
///  2. Dentro do grupo, com n colaboradores e L locais:
///     - n &lt;= L: a cada atendimento cada um avança um local; se n &lt; L, ficam vagos os últimos locais.
///     - n &gt; L: fila circular; quem sobra num dia atende no próximo, mantendo as quantidades
///       de atendimentos iguais, e os locais são deslocados a cada ciclo completo da fila.
/// </summary>
public static class RodizioEngine
{
    public static ResultadoRodizio Gerar(Dados dados, Rodizio rod, DateTime inicio, DateTime fim)
    {
        inicio = inicio.Date;
        fim = fim.Date;
        if (fim < inicio)
            throw new InvalidOperationException("A data final deve ser igual ou posterior à data inicial.");

        var locais = rod.Locais.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        if (locais.Count == 0)
            throw new InvalidOperationException("A escala não tem posições cadastradas.");

        var grupos = rod.GrupoIds
            .Select(id => dados.Grupos.FirstOrDefault(g => g.Id == id))
            .Where(g => g != null).Select(g => g!).ToList();
        if (grupos.Count == 0)
            throw new InvalidOperationException("A escala não tem grupos cadastrados.");

        var resultado = new ResultadoRodizio { Rodizio = rod, Inicio = inicio, Fim = fim, Locais = locais };
        var ocupacao = new Dictionary<(DateTime, Guid), List<string>>();

        // Ordena os eventos pelo dia da semana (começando na segunda) e horário, para o PDF ficar previsível.
        var porServico = grupos.GroupBy(g => g.ServicoId)
            .Select(x => (Servico: dados.Servicos.FirstOrDefault(s => s.Id == x.Key), Grupos: x.ToList()))
            .ToList();

        foreach (var (servico, lista) in porServico
                     .Where(x => x.Servico != null)
                     .OrderBy(x => x.Servico!.DiasSemana.Select(d => ((int)d + 6) % 7).DefaultIfEmpty(0).Min())
                     .ThenBy(x => x.Servico!.Horario))
        {
            var bloco = new BlocoServico
            {
                Servico = servico!,
                DiasAtendidos = servico!.DiasSemana.Distinct()
                    .Where(d => lista.Any(g => g.AtendeDia(d)))
                    .OrderBy(d => ((int)d + 6) % 7).ToList()
            };

            var todos = new Dictionary<Guid, Colaborador>();
            foreach (var g in lista)
                foreach (var c in Membros(dados, g))
                    todos[c.Id] = c;
            bloco.Colaboradores = todos.Values
                .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();

            foreach (var g in lista)
            {
                var n = Membros(dados, g).Count;
                if (n == 0)
                    resultado.Avisos.Add($"O grupo \"{g.Nome}\" não tem colaboradores.");
                else if (n < locais.Count)
                    resultado.Avisos.Add(
                        $"O grupo \"{g.Nome}\" tem {n} colaborador(es) para {locais.Count} posições: " +
                        "as últimas posições da lista ficarão sem responsável.");
            }

            // Dias da semana do evento que nenhum grupo atende: avisa (essas datas ficam fora da escala).
            foreach (var ds in servico!.DiasSemana.Distinct())
                if (!lista.Any(g => g.AtendeDia(ds)))
                    resultado.Avisos.Add($"Nenhum grupo atende {Util.NomeDia(ds).ToLower(Util.Pt)} no evento \"{servico.Nome}\": essas datas não entram na escala.");
            foreach (var g in lista)
                if (!servico.DiasSemana.Any(g.AtendeDia))
                    resultado.Avisos.Add($"O grupo \"{g.Nome}\" está marcado para dias em que o evento \"{servico.Nome}\" não acontece.");

            // O ciclo conta desde o início do ciclo do rodízio (ou do início do período, se anterior).
            var ancora = rod.InicioCiclo.Date > inicio ? inicio : rod.InicioCiclo.Date;
            // Quantas vezes cada grupo já atendeu (desde o início do ciclo): define a rotação dos locais.
            var atendimentos = new int[lista.Count];
            // Grupos com exceções de colaboradores usam a distribuição por histórico (ver Distribuidor).
            var vagas = new Dictionary<string, List<DateTime>>();   // datas com local vago por exceção
            var distribuidores = lista.Select(g => g.Membros.Any(m => m.Excecoes.Count > 0)
                ? new Distribuidor(Membros(dados, g).Count, locais.Count) : null).ToArray();

            // Revezamento dos grupos: em cada data, alternam-se apenas os grupos que atendem aquele dia
            // da semana. Cada conjunto de grupos possíveis tem a sua própria vez (ponteiro), para que
            // grupos de dias diferentes não interfiram entre si.
            var vez = new Dictionary<string, int>();
            var escolhidoNaUnidade = new Dictionary<string, int>();
            DateTime? unidadeAtual = null;
            foreach (var data in Ocorrencias(servico, ancora, fim))
            {
                var aptos = Enumerable.Range(0, lista.Count).Where(i => lista[i].AtendeDia(data.DayOfWeek)).ToList();
                if (aptos.Count == 0) continue;
                var chave = string.Join(",", aptos);

                // Unidade de revezamento: a data, ou a semana/mês quando o evento tem mais de um dia
                // (um grupo que atende vários dias cobre todos eles naquela semana; os grupos trocam por semana).
                var unidade = servico.DiasSemana.Count < 2
                    ? data
                    : servico.SemanaDoMes < 1
                        ? data.AddDays(-(((int)data.DayOfWeek + 6) % 7))   // segunda-feira da semana
                        : new DateTime(data.Year, data.Month, 1);
                if (unidadeAtual != unidade) { unidadeAtual = unidade; escolhidoNaUnidade.Clear(); }

                if (!escolhidoNaUnidade.TryGetValue(chave, out var gi))
                {
                    vez.TryGetValue(chave, out var v);
                    gi = aptos[v % aptos.Count];
                    vez[chave] = v + 1;
                    escolhidoNaUnidade[chave] = gi;
                }

                var grupo = lista[gi];
                int k = atendimentos[gi]++;              // nº de atendimentos anteriores deste grupo
                var membros = Membros(dados, grupo);
                var dia = new DiaEscala { Data = data, Grupo = grupo };

                int n = membros.Count;
                int L = locais.Count;

                if (distribuidores[gi] is Distribuidor dist)
                {
                    // Há exceções: só quem pode naquela data é escalado; o histórico mantém tudo equilibrado.
                    var excecoes = grupo.Membros.GroupBy(mb => mb.ColaboradorId).ToDictionary(x => x.Key, x => x.First());
                    var podem = Enumerable.Range(0, n)
                        .Where(i => !excecoes.TryGetValue(membros[i].Id, out var mb) || mb.PodeEm(data)).ToList();
                    var postos = dist.Escalar(podem);   // local j -> índice do membro (ou -1)
                    if (data < inicio) continue;
                    for (int j = 0; j < L; j++)
                    {
                        var posto = new Posto { Local = locais[j] };
                        if (postos[j] >= 0)
                        {
                            posto.Pessoa = membros[postos[j]];
                            Registrar(ocupacao, data, posto.Pessoa.Id, grupo.Nome);
                        }
                        dia.Postos.Add(posto);
                    }
                    if (podem.Count < Math.Min(n, L))
                    {
                        if (!vagas.TryGetValue(grupo.Nome, out var lv)) vagas[grupo.Nome] = lv = new List<DateTime>();
                        lv.Add(data);
                    }
                    bloco.Dias.Add(dia);
                    continue;
                }

                if (data < inicio) continue;

                if (n <= L)
                {
                    // Os n primeiros locais (os principais) são sempre ocupados; se faltar gente,
                    // ficam vagos os últimos da lista. Entre os locais ocupados, o local j recebe o
                    // membro (j - k) mod n: cada um avança um local por atendimento.
                    for (int j = 0; j < L; j++)
                    {
                        var posto = new Posto { Local = locais[j] };
                        if (j < n)
                        {
                            var i = (((j - k) % n) + n) % n;
                            posto.Pessoa = membros[i];
                            Registrar(ocupacao, data, membros[i].Id, grupo.Nome);
                        }
                        dia.Postos.Add(posto);
                    }
                }
                else
                {
                    // Sobram colaboradores: formam uma fila circular. A cada atendimento atendem os L
                    // seguintes da fila, então quem sobrou atende no próximo. Após um "ciclo" completo
                    // (K atendimentos, em que todos atendem o mesmo nº de vezes) os locais são deslocados
                    // em 1, de modo que cada um passe por todos os locais de forma equilibrada.
                    int K = n / Mdc(n, L);
                    int c = k / K;
                    for (int j = 0; j < L; j++)
                    {
                        int rank = (((j - c) % L) + L) % L;
                        var m = membros[(int)(((long)k * L + rank) % n)];
                        dia.Postos.Add(new Posto { Local = locais[j], Pessoa = m });
                        Registrar(ocupacao, data, m.Id, grupo.Nome);
                    }
                }

                bloco.Dias.Add(dia);
            }

            foreach (var (nomeGrupo, datas) in vagas)
                resultado.Avisos.Add($"Por causa de exceções, o grupo \"{nomeGrupo}\" fica com posição vaga em: " +
                                     string.Join(", ", datas.Select(d => d.ToString("dd/MM"))) + ".");

            resultado.Blocos.Add(bloco);
        }

        // Avisa quando a mesma pessoa cai em dois grupos no mesmo dia.
        foreach (var ((data, id), nomes) in ocupacao.Where(o => o.Value.Count > 1).OrderBy(o => o.Key.Item1))
        {
            var nome = dados.Colaboradores.FirstOrDefault(c => c.Id == id)?.Nome ?? "?";
            resultado.Avisos.Add($"{nome} está escalado(a) em mais de um grupo em {data:dd/MM/yyyy}: {string.Join(", ", nomes)}.");
        }

        return resultado;
    }

    /// <summary>Datas do evento entre as datas dadas (todos os dias marcados), em ordem cronológica.</summary>
    public static IEnumerable<DateTime> Ocorrencias(Servico s, DateTime de, DateTime ate) =>
        s.DiasSemana.Distinct().SelectMany(d => OcorrenciasDoDia(d, s.SemanaDoMes, de, ate)).OrderBy(d => d);

    static IEnumerable<DateTime> OcorrenciasDoDia(DayOfWeek dia, int semanaDoMes, DateTime de, DateTime ate)
    {
        if (semanaDoMes < 1)
        {
            for (var d = de.AddDays(((int)dia - (int)de.DayOfWeek + 7) % 7); d <= ate; d = d.AddDays(7))
                yield return d;
            yield break;
        }

        for (var mes = new DateTime(de.Year, de.Month, 1); mes <= ate; mes = mes.AddMonths(1))
        {
            DateTime d;
            if (semanaDoMes >= 5)
            {
                var ultimo = mes.AddMonths(1).AddDays(-1);
                d = ultimo.AddDays(-(((int)ultimo.DayOfWeek - (int)dia + 7) % 7));
            }
            else
            {
                d = mes.AddDays(((int)dia - (int)mes.DayOfWeek + 7) % 7 + 7 * (semanaDoMes - 1));
            }
            if (d >= de && d <= ate) yield return d;
        }
    }

    static int Mdc(int a, int b) => b == 0 ? a : Mdc(b, a % b);

    /// <summary>
    /// Distribuição para grupos com exceções (colaborador que não pode em certos dias). Em cada data:
    /// atendem primeiro os que atenderam menos vezes (e há mais tempo), e cada um vai para o local em
    /// que esteve menos vezes, evitando repetir o último e preferindo avançar um local. Assim quem
    /// faltou por exceção recupera nos próximos cultos, e os locais continuam equilibrados.
    /// Os primeiros locais da lista são sempre os ocupados.
    /// </summary>
    sealed class Distribuidor
    {
        readonly int L;
        readonly int[] vezes, ultimaVez, ultimoLocal;
        readonly int[,] vezesNoLocal;
        int sequencia;

        public Distribuidor(int membros, int locais)
        {
            L = locais;
            vezes = new int[membros];
            ultimaVez = Enumerable.Repeat(-1, membros).ToArray();
            ultimoLocal = Enumerable.Repeat(-1, membros).ToArray();
            vezesNoLocal = new int[membros, locais];
        }

        /// <summary>Recebe quem pode atender; devolve, para cada local, o índice do membro (-1 = vago).</summary>
        public int[] Escalar(List<int> podem)
        {
            var escolhidos = podem
                .OrderBy(m => vezes[m]).ThenBy(m => ultimaVez[m]).ThenBy(m => m)
                .Take(Math.Min(L, podem.Count)).ToList();

            var locais = Atribuir(escolhidos);
            var postos = Enumerable.Repeat(-1, L).ToArray();
            for (int i = 0; i < escolhidos.Count; i++)
            {
                int m = escolhidos[i], j = locais[i];
                postos[j] = m;
                vezes[m]++;
                ultimaVez[m] = sequencia;
                vezesNoLocal[m, j]++;
                ultimoLocal[m] = j;
            }
            sequencia++;
            return postos;
        }

        int Custo(int m, int j)
        {
            int preferido = ultimoLocal[m] >= 0 ? ultimoLocal[m] + 1 : m;   // avançar um local
            return vezesNoLocal[m, j] * 100 + (ultimoLocal[m] == j ? 50 : 0) + (((j - preferido) % L) + L) % L;
        }

        /// <summary>Menor custo total para colocar os escolhidos nos primeiros locais (programação dinâmica).</summary>
        int[] Atribuir(List<int> escolhidos)
        {
            int c = escolhidos.Count;
            if (c == 0) return Array.Empty<int>();
            if (c > 12)   // grupos enormes: distribuição gulosa, já suficiente
            {
                var livres = Enumerable.Range(0, c).ToList();
                return escolhidos.Select(m =>
                {
                    var j = livres.OrderBy(x => Custo(m, x)).First();
                    livres.Remove(j);
                    return j;
                }).ToArray();
            }

            int total = 1 << c;
            var melhor = Enumerable.Repeat(int.MaxValue, total).ToArray();
            var escolha = new int[total];
            melhor[0] = 0;
            for (int mask = 0; mask < total; mask++)
            {
                if (melhor[mask] == int.MaxValue) continue;
                int i = System.Numerics.BitOperations.PopCount((uint)mask);   // próximo membro a posicionar
                if (i >= c) continue;
                for (int j = 0; j < c; j++)
                {
                    if ((mask & (1 << j)) != 0) continue;
                    int novo = mask | (1 << j), v = melhor[mask] + Custo(escolhidos[i], j);
                    if (v < melhor[novo]) { melhor[novo] = v; escolha[novo] = j; }
                }
            }

            var res = new int[c];
            for (int mask = total - 1, i = c - 1; i >= 0; i--)
            {
                res[i] = escolha[mask];
                mask &= ~(1 << res[i]);
            }
            return res;
        }
    }

    static List<Colaborador> Membros(Dados dados, Grupo g) =>
        g.IdsColaboradores
            .Select(id => dados.Colaboradores.FirstOrDefault(c => c.Id == id))
            .Where(c => c != null).Select(c => c!)
            .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    static void Registrar(Dictionary<(DateTime, Guid), List<string>> ocupacao, DateTime data, Guid id, string grupo)
    {
        if (!ocupacao.TryGetValue((data, id), out var l))
            ocupacao[(data, id)] = l = new List<string>();
        l.Add(grupo);
    }
}
