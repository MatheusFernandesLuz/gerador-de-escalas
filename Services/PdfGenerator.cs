using System.IO;
using GeradorEscalas.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GeradorEscalas.Services;

/// <summary>
/// Gera o PDF pensado para impressão em livreto: para cada evento, 1 página de capa + 3 páginas de
/// escala (ou capa + 7... quando não couber). A disposição e as fontes vêm de Rodizio.Pdf.
/// </summary>
public static class PdfGenerator
{
    // ───────────── Aparência: só texto e linhas finas, sem áreas preenchidas (economia de tinta) ─────────────
    static readonly string Escuro = Colors.Grey.Darken4;      // textos e títulos
    static readonly string Medio = Colors.Grey.Darken2;       // textos secundários
    static readonly string Zebra = "#F2F2F2";                 // cinza bem claro: guia a leitura gastando pouca tinta
    static readonly string Linha = Colors.Grey.Lighten1;

    const string Fonte = "Arial";

    // A4 em pontos e margem mínima (~5 mm, dentro da área imprimível da maioria das impressoras).
    const float LarguraA4 = 595, AlturaA4 = 842, Margem = 15;
    const float LarguraUtil = LarguraA4 - 2 * Margem;
    const float AlturaUtil = AlturaA4 - 2 * Margem;

    const int MaxPaginasEscala = 3;          // capa + 3 = 4 páginas por evento (livreto); se não couber, capa + 7...
    // A fonte da escala vem da configuração do rodízio (padrão 14 pt); só é reduzida se a página não comportar.
    const float FonteMinTabela = 8;
    const float EspacoEntreTabelas = 10;

    public static void Gerar(ResultadoRodizio r, Configuracao cfg, string caminho)
    {
        QuestPDF.Settings.License = LicenseType.Community; // gratuita para entidades sem fins lucrativos

        byte[]? logo = null;
        if (!string.IsNullOrWhiteSpace(cfg.CaminhoLogo) && File.Exists(cfg.CaminhoLogo))
            logo = File.ReadAllBytes(cfg.CaminhoLogo);

        Document.Create(doc =>
        {
            if (r.Blocos.Count == 0)
            {
                doc.Page(p =>
                {
                    Pagina(p);
                    p.Content().AlignCenter().AlignMiddle()
                        .Text("Nenhum evento encontrado para os grupos desta escala.").FontSize(16);
                });
                return;
            }

            foreach (var bloco in r.Blocos)
            {
                Capa(doc, r, bloco, cfg, logo);
                Escala(doc, r, bloco, r.Rodizio.Pdf);
            }
        }).GeneratePdf(caminho);
    }

    /// <summary>Lista simples dos colaboradores de um cargo: nº, nome e telefone (econômica em tinta).</summary>
    public static void GerarListaCargo(Cargo cargo, List<Colaborador> colaboradores, Configuracao cfg, string caminho)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontFamily(Fonte).FontColor(Escuro).FontSize(13));

            page.Header().PaddingBottom(14).Column(h =>
            {
                if (!string.IsNullOrWhiteSpace(cfg.NomeIgreja))
                    h.Item().Text(cfg.NomeIgreja.ToUpper(Util.Pt)).FontSize(11).SemiBold().FontColor(Medio).LetterSpacing(0.05f);
                h.Item().Text($"Colaboradores — {cargo.Nome}").FontSize(22).Bold();
                h.Item().Text($"{colaboradores.Count} {(colaboradores.Count == 1 ? "pessoa" : "pessoas")} • {DateTime.Today:dd/MM/yyyy}")
                    .FontSize(11).FontColor(Medio);
                h.Item().PaddingTop(8).LineHorizontal(1).LineColor(Medio);
            });

            page.Content().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(34);
                    c.RelativeColumn(3);
                    c.RelativeColumn(2);
                });

                IContainer Cab(IContainer c) =>
                    c.BorderBottom(1.5f).BorderColor(Medio).PaddingVertical(6).PaddingHorizontal(4)
                     .DefaultTextStyle(x => x.FontSize(11).Bold());
                t.Header(h =>
                {
                    h.Cell().Element(Cab).Text("Nº");
                    h.Cell().Element(Cab).Text("NOME");
                    h.Cell().Element(Cab).Text("TELEFONE");
                });

                for (int i = 0; i < colaboradores.Count; i++)
                {
                    var c = colaboradores[i];
                    string fundo = i % 2 == 1 ? Zebra : (string)Colors.White;
                    IContainer Cel(IContainer x) =>
                        x.Background(fundo).BorderBottom(0.5f).BorderColor(Linha).PaddingVertical(6).PaddingHorizontal(4);

                    t.Cell().Element(Cel).Text($"{i + 1}").FontColor(Medio);
                    t.Cell().Element(Cel).Text(c.Nome).SemiBold();
                    t.Cell().Element(Cel).Text(c.Telefone);
                }
            });

            page.Footer().AlignRight().Text(x =>
            {
                x.DefaultTextStyle(st => st.FontSize(9).FontColor(Medio));
                x.Span("Página ");
                x.CurrentPageNumber();
                x.Span(" de ");
                x.TotalPages();
            });
        })).GeneratePdf(caminho);
    }

    static void Pagina(PageDescriptor p)
    {
        p.Size(PageSizes.A4);   // sempre retrato
        p.Margin(Margem);
        p.DefaultTextStyle(t => t.FontFamily(Fonte).FontColor(Escuro));
    }

    static string Cap(string t) => t.Length == 0 ? t : char.ToUpper(t[0]) + t[1..];

    /// <summary>"Janeiro a Junho de 2027", "Dezembro de 2026 a Maio de 2027" ou "05/01/2027 a 20/03/2027".</summary>
    static string Periodo(DateTime ini, DateTime fim)
    {
        bool mesesCheios = ini.Day == 1 && fim.AddDays(1).Day == 1;
        if (!mesesCheios) return $"{ini:dd/MM/yyyy} a {fim:dd/MM/yyyy}";

        string Mes(DateTime d) => Cap(d.ToString("MMMM", Util.Pt));
        if (ini.Year == fim.Year)
            return ini.Month == fim.Month ? $"{Mes(ini)} de {ini.Year}" : $"{Mes(ini)} a {Mes(fim)} de {fim.Year}";
        return $"{Mes(ini)} de {ini.Year} a {Mes(fim)} de {fim.Year}";
    }

    // ───────────────────────── Medição de texto (estimativa) ─────────────────────────

    // Medidas reais da fonte Arial instalada no Windows (largura exata de cada letra).
    static readonly System.Windows.Media.GlyphTypeface? ArialNormal = CarregarFonte(System.Windows.FontWeights.Normal);
    static readonly System.Windows.Media.GlyphTypeface? ArialNegrito = CarregarFonte(System.Windows.FontWeights.Bold);

    static System.Windows.Media.GlyphTypeface? CarregarFonte(System.Windows.FontWeight peso)
    {
        try
        {
            var tf = new System.Windows.Media.Typeface(new System.Windows.Media.FontFamily(Fonte),
                System.Windows.FontStyles.Normal, peso, System.Windows.FontStretches.Normal);
            return tf.TryGetGlyphTypeface(out var g) ? g : null;
        }
        catch { return null; }
    }

    /// <summary>Largura (pt) de um texto em Arial, medida com as dimensões reais da fonte (+2% de folga).</summary>
    static float Largura(string texto, float fonte, bool negrito)
    {
        var g = negrito ? ArialNegrito : ArialNormal;
        double em = 0;
        foreach (var ch in texto)
        {
            if (g != null && g.CharacterToGlyphMap.TryGetValue(ch, out var glifo))
                em += g.AdvanceWidths[glifo];
            else
                em += ch == ' ' ? 0.28 : char.IsUpper(ch) ? (negrito ? 0.76 : 0.72) : 0.58;   // reserva, se a fonte faltar
        }
        return (float)(em * fonte * 1.02);
    }

    /// <summary>Quantas linhas o texto ocupa numa coluna, quebrando apenas nos espaços.</summary>
    static int Linhas(string texto, float fonte, bool negrito, float largura)
    {
        int linhas = 1;
        float atual = 0, espaco = Largura(" ", fonte, negrito);
        foreach (var palavra in texto.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            float w = Largura(palavra, fonte, negrito);
            if (atual > 0 && atual + espaco + w > largura) { linhas++; atual = w; }
            else atual += (atual > 0 ? espaco : 0) + w;
        }
        return linhas;
    }

    const float AlturaLinhaTexto = 1.15f;   // altura de uma linha de texto da Arial em relação à fonte

    // ───────────────────────── Capa (sempre 1 página) ─────────────────────────

    static void Capa(IDocumentContainer doc, ResultadoRodizio r, BlocoServico b, Configuracao cfg, byte[]? logo)
    {
        var s = b.Servico;
        var quando = $"{Cap(b.DescricaoDias)} • {s.Horario:hh\\:mm}";   // só os dias atendidos pelos grupos
        var periodo = Periodo(r.Inicio, r.Fim);

        const float alturaLogo = 115, fIgreja = 15, fTitulo = 27, fQuando = 21, fServico = 14, fPeriodo = 14, fSecao = 14;

        // Lista de colaboradores em tamanho confortável (não precisa ocupar a página toda):
        // 1 coluna até 12 pessoas; acima disso, 2 colunas. Só reduz se nome + telefone não couberem.
        var pessoas = b.Colaboradores;
        int colunas = pessoas.Count > 12 ? 2 : 1;
        int linhasLista = Math.Max(1, (int)Math.Ceiling(pessoas.Count / (double)colunas));
        const float vao = 22;
        float larguraColuna = (LarguraUtil - vao * (colunas - 1)) / colunas;

        // Telefone maior que o nome, para facilitar a leitura ao ligar em caso de falta ou troca.
        float fLista = Math.Clamp(r.Rodizio.Pdf.FonteNomesCapa, 6, 30);
        float fTelefone = Math.Clamp(r.Rodizio.Pdf.FonteTelefoneCapa, 6, 30);
        while (fLista > 6 && fTelefone > 6 &&
               pessoas.Any(p => Largura(p.Nome, fLista, true) + Largura(p.Telefone, fTelefone, false) + 14 > larguraColuna))
        {
            fLista -= 0.5f;
            fTelefone -= 0.5f;
        }
        float alturaLinha = fTelefone * 1.85f;

        doc.Page(page =>
        {
            Pagina(page);
            page.Content().ScaleToFit().Column(col =>
            {
                if (logo != null)
                    col.Item().PaddingBottom(10).AlignCenter().Height(alturaLogo).Image(logo).FitArea();

                if (!string.IsNullOrWhiteSpace(cfg.NomeIgreja))
                    col.Item().PaddingBottom(8).AlignCenter().Text(cfg.NomeIgreja.ToUpper(Util.Pt))
                        .FontSize(fIgreja).SemiBold().FontColor(Medio).LetterSpacing(0.05f);

                col.Item().PaddingTop(8).PaddingBottom(10).AlignCenter().Text(r.Rodizio.TituloExibicao)
                    .FontSize(fTitulo).Bold();

                col.Item().PaddingBottom(10).BorderTop(1.5f).BorderBottom(1.5f).BorderColor(Medio)
                    .PaddingVertical(9).AlignCenter().Text(quando).FontSize(fQuando).Bold();

                col.Item().PaddingBottom(4).AlignCenter().Text(s.Nome).FontSize(fServico).FontColor(Medio);
                col.Item().PaddingBottom(18).AlignCenter().Text(periodo).FontSize(fPeriodo).SemiBold().FontColor(Medio);

                col.Item().PaddingBottom(6).Text("COLABORADORES").FontSize(fSecao).Bold().LetterSpacing(0.08f);
                col.Item().PaddingBottom(4).LineHorizontal(1).LineColor(Medio);

                col.Item().Row(row =>
                {
                    for (int c = 0; c < colunas; c++)
                    {
                        if (c > 0) row.ConstantItem(vao);
                        var parte = pessoas.Skip(c * linhasLista).Take(linhasLista).ToList();
                        row.RelativeItem().Column(lista =>
                        {
                            foreach (var p in parte)
                                lista.Item().Height(alturaLinha).BorderBottom(0.5f).BorderColor(Linha)
                                    .PaddingHorizontal(4).AlignMiddle().Row(linha =>
                                    {
                                        linha.RelativeItem().Text(p.Nome).FontSize(fLista).SemiBold();
                                        linha.AutoItem().PaddingLeft(10).Text(p.Telefone).FontSize(fTelefone).FontColor(Medio);
                                    });
                        });
                    }
                });
            });
        });
    }

    // ───────────────────────── Escala ─────────────────────────

    /// <summary>Um dia dentro de uma linha da tabela (data + quem atende em cada local).</summary>
    record Celula(string Data, List<string?> Nomes);

    /// <summary>Uma linha da tabela: um ou mais dias (vários quando os dias da semana ficam lado a lado).</summary>
    record LinhaTab(List<Celula?> Dias);

    record Secao(string Titulo, List<LinhaTab> Linhas);

    class Medidas
    {
        public float Fonte, FonteCab, LarguraData, LarguraColuna;
        public int Grupos;                    // quantos dias da semana lado a lado (1 = disposição normal)
        public List<string> TitulosGrupos = new();
    }

    static void Escala(IDocumentContainer doc, ResultadoRodizio r, BlocoServico b, ConfigPdf cfg)
    {
        if (b.Dias.Count == 0)
        {
            doc.Page(page =>
            {
                Pagina(page);
                page.Content().AlignCenter().AlignMiddle().Text("Nenhuma data neste período.").FontSize(16);
            });
            return;
        }

        bool porMes = b.Servico.SemanaDoMes < 1;
        var diasSemana = b.DiasAtendidos.Count > 0
            ? b.DiasAtendidos
            : b.Servico.DiasSemana.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList();
        bool ladoALado = cfg.DiasLadoALado && diasSemana.Count > 1;
        int colunasTabelas = Math.Clamp(cfg.TabelasLadoALado, 1, 3);

        // ── Monta as linhas ──
        // Lado a lado: cada linha é uma semana (evento semanal) ou um mês (evento mensal),
        // com uma coluna de dia para cada dia da semana do evento.
        // Sempre só dia e mês (sem dia da semana e sem ano): mais limpo de ler.
        Func<DiaEscala, string> textoData = d => $"{d.Data:dd/MM}";

        Celula Cel(DiaEscala d) => new(textoData(d), d.Postos.Select(p => p.Nome).ToList());

        List<LinhaTab> MontarLinhas(IEnumerable<DiaEscala> dias)
        {
            if (!ladoALado) return dias.Select(d => new LinhaTab(new List<Celula?> { Cel(d) })).ToList();
            return dias
                .GroupBy(d => porMes ? d.Data.AddDays(-(((int)d.Data.DayOfWeek + 6) % 7)) : new DateTime(d.Data.Year, d.Data.Month, 1))
                .Select(g => new LinhaTab(diasSemana
                    .Select(ds => g.FirstOrDefault(x => x.Data.DayOfWeek == ds) is DiaEscala dia ? Cel(dia) : null)
                    .ToList()))
                .ToList();
        }

        // ── Seções (tabelas): uma por mês (evento semanal) ou blocos de linhas (evento mensal) ──
        var secoes = new List<Secao>();
        if (porMes)
        {
            foreach (var g in b.Dias.GroupBy(d => new DateTime(d.Data.Year, d.Data.Month, 1)))
                secoes.Add(new Secao(Cap(g.Key.ToString("MMMM 'de' yyyy", Util.Pt)), MontarLinhas(g)));
        }
        else
        {
            var linhas = MontarLinhas(b.Dias);
            int partes = Math.Clamp((int)Math.Ceiling(linhas.Count / 24.0), 1, MaxPaginasEscala);
            foreach (var parte in Distribuir(linhas, partes)) secoes.Add(new Secao("", parte));
        }

        var titulos = ladoALado ? diasSemana.Select(d => Util.NomeDia(d).ToUpper(Util.Pt)).ToList() : new List<string>();
        var todas = secoes.SelectMany(sc => sc.Linhas).ToList();
        Medidas MedirCom(float f) => Medir(f, r.Locais, todas, colunasTabelas, titulos);
        float AlturaCom(Medidas m, List<Secao> pg, float padV) => AlturaPagina(m, pg, r.Locais, colunasTabelas, padV);

        // ── Paginação ──
        float fonteCfg = Math.Clamp(cfg.FonteEscala, FonteMinTabela, 30);
        List<List<Secao>> porPagina;
        if (porMes)
        {
            var mFixa = MedirCom(fonteCfg);
            float Altura(List<Secao> pg) => AlturaCom(mFixa, pg, 3);
            int necessarias = PaginasNecessarias(secoes, Altura);

            // Preferência: 3 fileiras de tabelas por página, até 3 páginas
            // (uma tabela por fileira: 3 meses = 1 página, 6 = 2, 9 = 3, 12 = 4 por página).
            int porPaginaPreferido = 3 * colunasTabelas;
            int paginas = Math.Min(MaxPaginasEscala, (int)Math.Ceiling(secoes.Count / (double)porPaginaPreferido));
            if (necessarias > paginas)
            {
                if (necessarias <= MaxPaginasEscala)
                    paginas = necessarias;   // usa as páginas livres do livreto de 4 páginas
                else
                {
                    // Antes de aumentar o livreto, tolera reduzir até 1 pt (diferença quase imperceptível).
                    var mTolerancia = MedirCom(Math.Max(FonteMinTabela, fonteCfg - 1));
                    if (PaginasNecessarias(secoes, pg => AlturaCom(mTolerancia, pg, 3)) <= MaxPaginasEscala)
                        paginas = MaxPaginasEscala;
                    else
                        // Período longo demais para 3 páginas: aumenta o livreto em múltiplos de 4 páginas
                        // (capa + 7, capa + 11...), usando as páginas extras para dar folga às linhas.
                        paginas = Math.Min(secoes.Count,
                            MaxPaginasEscala + 4 * (int)Math.Ceiling((necessarias - MaxPaginasEscala) / 4.0));
                }
            }
            porPagina = DividirEquilibrado(secoes, paginas, Altura);
        }
        else
        {
            porPagina = Distribuir(secoes, Math.Max(1, (int)Math.Ceiling(secoes.Count / (double)colunasTabelas)));
        }

        // Fonte escolhida pelo usuário; só é reduzida se alguma página não comportar a escala.
        float fonte = fonteCfg;
        while (fonte > FonteMinTabela && porPagina.Any(pg => AlturaCom(MedirCom(fonte), pg, 3) > AlturaUtil))
            fonte -= 0.5f;
        var m = MedirCom(fonte);

        foreach (var pagina in porPagina)
        {
            // Esticar: distribui a sobra da página entre as linhas (a fileira mais alta define a altura).
            float padV = 4;
            if (cfg.EsticarLinhas)
            {
                float alturaMin = AlturaCom(m, pagina, 3);
                int linhasAltura = Fileiras(pagina, colunasTabelas).Sum(f => f.Max(sc => sc.Linhas.Count));
                float sobra = Math.Max(0, AlturaUtil - alturaMin - 4);
                padV = 3 + Math.Min(sobra / (2f * Math.Max(1, linhasAltura)), fonte * 1.1f);
            }

            doc.Page(page =>
            {
                Pagina(page);
                page.DefaultTextStyle(t => t.FontFamily(Fonte).FontColor(Escuro).FontSize(fonte));
                page.Content().ScaleToFit().Column(col =>
                {
                    col.Spacing(EspacoEntreTabelas);
                    foreach (var fileira in Fileiras(pagina, colunasTabelas))
                    {
                        col.Item().Row(row =>
                        {
                            row.Spacing(EspacoEntreTabelas);
                            for (int c = 0; c < colunasTabelas; c++)
                            {
                                if (c < fileira.Count)
                                {
                                    var secao = fileira[c];
                                    row.RelativeItem().Element(x => Tabela(x, r.Locais, secao, m, padV));
                                }
                                else row.RelativeItem();   // mantém a largura das tabelas na última fileira
                            }
                        });
                    }
                });
            });
        }
    }

    /// <summary>Agrupa as tabelas da página em fileiras de 'colunas' tabelas lado a lado.</summary>
    static List<List<Secao>> Fileiras(List<Secao> pagina, int colunas) =>
        pagina.Select((s, i) => (s, i)).GroupBy(x => x.i / colunas).Select(g => g.Select(x => x.s).ToList()).ToList();

    /// <summary>Menor número de páginas em que as seções (em ordem) cabem, sem passar da altura útil.</summary>
    static int PaginasNecessarias(List<Secao> secoes, Func<List<Secao>, float> altura)
    {
        int paginas = 0;
        var atual = new List<Secao>();
        foreach (var s in secoes)
        {
            atual.Add(s);
            if (atual.Count > 1 && altura(atual) > AlturaUtil)
            {
                atual.RemoveAt(atual.Count - 1);
                paginas++;
                atual = new List<Secao> { s };
            }
        }
        return paginas + (atual.Count > 0 ? 1 : 0);
    }

    /// <summary>
    /// Divide as seções (em ordem) em 'partes' páginas, deixando as páginas com alturas o mais parecidas
    /// possível (minimiza a página mais cheia).
    /// </summary>
    static List<List<Secao>> DividirEquilibrado(List<Secao> secoes, int partes, Func<List<Secao>, float> altura)
    {
        int n = secoes.Count;
        partes = Math.Clamp(partes, 1, n);
        float Custo(int i, int j) => altura(secoes.GetRange(i, j - i));   // seções de i até j-1

        var melhor = new float[partes + 1, n + 1];
        var corte = new int[partes + 1, n + 1];
        for (int p = 0; p <= partes; p++)
            for (int j = 0; j <= n; j++) melhor[p, j] = float.MaxValue;
        melhor[0, 0] = 0;
        for (int p = 1; p <= partes; p++)
            for (int j = p; j <= n; j++)
                for (int i = p - 1; i < j; i++)
                {
                    if (melhor[p - 1, i] == float.MaxValue) continue;
                    float v = Math.Max(melhor[p - 1, i], Custo(i, j));
                    if (v < melhor[p, j]) { melhor[p, j] = v; corte[p, j] = i; }
                }

        var res = new List<List<Secao>>();
        for (int p = partes, j = n; p > 0; p--)
        {
            int i = corte[p, j];
            res.Insert(0, secoes.GetRange(i, j - i));
            j = i;
        }
        return res;
    }

    /// <summary>Divide a lista em 'partes' pedaços de tamanhos o mais parecidos possível (maiores primeiro).</summary>
    static List<List<T>> Distribuir<T>(List<T> itens, int partes)
    {
        var res = new List<List<T>>();
        partes = Math.Max(1, Math.Min(partes, Math.Max(1, itens.Count)));
        int baseN = itens.Count / partes, extra = itens.Count % partes, i = 0;
        for (int p = 0; p < partes; p++)
        {
            int n = baseN + (p < extra ? 1 : 0);
            res.Add(itens.GetRange(i, n));
            i += n;
        }
        return res;
    }

    static Medidas Medir(float fonte, List<string> locais, List<LinhaTab> linhas, int colunasTabelas, List<string> titulosGrupos)
    {
        var m = new Medidas { Fonte = fonte, Grupos = Math.Max(1, titulosGrupos.Count), TitulosGrupos = titulosGrupos };
        float larguraTabela = (LarguraUtil - EspacoEntreTabelas * (colunasTabelas - 1)) / colunasTabelas;

        float maiorData = linhas.SelectMany(l => l.Dias).Where(c => c != null)
                                .Select(c => Largura(c!.Data, fonte, true)).DefaultIfEmpty(30).Max();
        m.LarguraData = maiorData + 12;
        m.LarguraColuna = Math.Max(12, (larguraTabela - m.Grupos * m.LarguraData) / (m.Grupos * locais.Count) - 10);

        // Cabeçalho das colunas: reduz o necessário para a maior palavra (ex.: "ESTACIONAMENTO")
        // caber inteira numa linha, sem ser cortada no meio.
        float maiorPalavra = locais.SelectMany(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                                   .Select(w => Largura(w, 1, true)).DefaultIfEmpty(1).Max();
        m.FonteCab = Math.Max(6f, Math.Min(fonte * 0.8f, 0.95f * m.LarguraColuna / maiorPalavra));
        return m;
    }

    static float AlturaTitulo(Medidas m) => (m.Fonte + 1) * AlturaLinhaTexto + 2 * 5;

    static float AlturaCabecalho(Medidas m, List<string> locais)
    {
        float h = locais.Max(l => Linhas(l, m.FonteCab, true, m.LarguraColuna)) * m.FonteCab * AlturaLinhaTexto + 2 * 5 + 3;
        if (m.Grupos > 1) h += m.FonteCab * AlturaLinhaTexto + 2 * 4 + 1;   // linha com o nome do dia da semana
        return h;
    }

    static int LinhasDaLinha(Medidas m, LinhaTab l) =>
        l.Dias.Where(c => c != null).SelectMany(c => c!.Nomes)
              .Select(n => Linhas(n ?? "—", m.Fonte, false, m.LarguraColuna)).DefaultIfEmpty(1).Max();

    static float AlturaSecao(Medidas m, Secao s, List<string> locais, float padV)
    {
        float total = AlturaCabecalho(m, locais);
        if (s.Titulo.Length > 0) total += AlturaTitulo(m);
        total += s.Linhas.Sum(l => LinhasDaLinha(m, l) * m.Fonte * AlturaLinhaTexto + 2 * padV + 0.5f);
        return total;
    }

    static float AlturaPagina(Medidas m, List<Secao> secoes, List<string> locais, int colunasTabelas, float padV)
    {
        var fileiras = Fileiras(secoes, colunasTabelas);
        return EspacoEntreTabelas * (fileiras.Count - 1)
               + fileiras.Sum(f => f.Max(sc => AlturaSecao(m, sc, locais, padV)));
    }

    static void Tabela(IContainer container, List<string> locais, Secao secao, Medidas m, float padV)
    {
        int L = locais.Count;
        container.Column(col =>
        {
            if (secao.Titulo.Length > 0)
                col.Item().PaddingVertical(5).PaddingHorizontal(2)
                    .Text(secao.Titulo.ToUpper(Util.Pt)).FontSize(m.Fonte + 1).Bold()
                    .FontColor(Escuro).LetterSpacing(0.04f);

            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    for (int g = 0; g < m.Grupos; g++)
                    {
                        c.ConstantColumn(m.LarguraData);
                        for (int j = 0; j < L; j++) c.RelativeColumn();
                    }
                });

                IContainer Cab(IContainer c) =>
                    c.BorderBottom(1.5f).BorderColor(Medio)
                     .PaddingVertical(5).PaddingHorizontal(5).AlignMiddle()
                     .DefaultTextStyle(x => x.FontSize(m.FonteCab).Bold().FontColor(Escuro));

                // Dias da semana lado a lado: uma linha com o nome de cada dia sobre o seu grupo de colunas.
                if (m.Grupos > 1)
                {
                    for (int g = 0; g < m.Grupos; g++)
                        t.Cell().ColumnSpan((uint)(L + 1)).BorderTop(1.5f).BorderColor(Medio)
                            .Element(x => g > 0 ? x.BorderLeft(1).BorderColor(Medio) : x)
                            .PaddingVertical(4).AlignCenter()
                            .Text(m.TitulosGrupos[g]).FontSize(m.FonteCab).Bold().LetterSpacing(0.04f);
                }

                for (int g = 0; g < m.Grupos; g++)
                {
                    int grupo = g;
                    t.Cell().Element(x => m.Grupos == 1 ? x.BorderTop(1.5f).BorderColor(Medio) : x)
                        .Element(x => grupo > 0 ? x.BorderLeft(1).BorderColor(Medio) : x)
                        .Element(Cab).Text("DATA");
                    foreach (var l in locais)
                        t.Cell().Element(x => m.Grupos == 1 ? x.BorderTop(1.5f).BorderColor(Medio) : x)
                            .Element(Cab).Text(l);
                }

                for (int i = 0; i < secao.Linhas.Count; i++)
                {
                    var linha = secao.Linhas[i];
                    string fundo = i % 2 == 1 ? Zebra : (string)Colors.White;

                    IContainer Cel(IContainer c, bool separador) =>
                        (separador ? c.BorderLeft(1).BorderColor(Medio) : c)
                         .Background(fundo).BorderBottom(0.5f).BorderColor(Linha)
                         .PaddingVertical(padV).PaddingHorizontal(5).AlignMiddle();

                    for (int g = 0; g < m.Grupos; g++)
                    {
                        bool sep = g > 0;
                        var cel = g < linha.Dias.Count ? linha.Dias[g] : null;
                        if (cel == null)
                        {
                            // Dia que não existe nessa semana (início/fim do mês): células vazias.
                            t.Cell().Element(x => Cel(x, sep)).Text("");
                            for (int j = 0; j < L; j++) t.Cell().Element(x => Cel(x, false)).Text("");
                            continue;
                        }

                        t.Cell().Element(x => Cel(x, sep)).Text(cel.Data).Bold();
                        foreach (var nome in cel.Nomes)
                        {
                            if (nome == null) t.Cell().Element(x => Cel(x, false)).Text("—").FontColor(Medio);
                            else t.Cell().Element(x => Cel(x, false)).Text(nome);
                        }
                    }
                }
            });
        });
    }
}
