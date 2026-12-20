using System.Diagnostics;
using System.IO;
using GeradorEscalas.Models;

namespace GeradorEscalas.Services;

/// <summary>Salva o PDF do rodízio na pasta configurada (padrão: Downloads) e o abre.</summary>
public static class ArquivoPdf
{
    /// <summary>Gera o PDF e devolve o caminho do arquivo salvo. Lança exceção se não conseguir.</summary>
    public static string Salvar(ResultadoRodizio res, Configuracao cfg)
    {
        var invalidos = Path.GetInvalidFileNameChars();
        var nome = new string(res.Rodizio.Nome.Select(c => invalidos.Contains(c) ? '_' : c).ToArray())
            .Trim().Replace(' ', '_');
        if (nome.Length == 0) nome = "Rodizio";

        var pasta = DataStore.PastaPdf(cfg);
        var caminho = Path.Combine(pasta, $"{nome}_{res.Inicio:yyyyMMdd}_{res.Fim:yyyyMMdd}.pdf");

        // A capa deve listar também quem entrou como substituto fora do grupo (trocas manuais).
        foreach (var bloco in res.Blocos)
        {
            var todos = bloco.Colaboradores.ToDictionary(c => c.Id);
            foreach (var dia in bloco.Dias)
                foreach (var p in dia.Postos)
                    if (p.Pessoa != null) todos[p.Pessoa.Id] = p.Pessoa;
            bloco.Colaboradores = todos.Values
                .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        Directory.CreateDirectory(pasta);
        try
        {
            PdfGenerator.Gerar(res, cfg, caminho);
        }
        catch (IOException)
        {
            // O arquivo com esse nome está aberto (ex.: no leitor de PDF): salva com outro nome.
            caminho = Path.Combine(pasta, $"{nome}_{res.Inicio:yyyyMMdd}_{res.Fim:yyyyMMdd}_{DateTime.Now:HHmmss}.pdf");
            PdfGenerator.Gerar(res, cfg, caminho);
        }
        return caminho;
    }

    /// <summary>Gera a lista simples de colaboradores de um cargo e devolve o caminho do arquivo.</summary>
    public static string SalvarListaCargo(Cargo cargo, List<Colaborador> colaboradores, Configuracao cfg)
    {
        var invalidos = Path.GetInvalidFileNameChars();
        var nome = new string(cargo.Nome.Select(c => invalidos.Contains(c) ? '_' : c).ToArray()).Trim().Replace(' ', '_');
        if (nome.Length == 0) nome = "Cargo";

        var pasta = DataStore.PastaPdf(cfg);
        Directory.CreateDirectory(pasta);
        var caminho = Path.Combine(pasta, $"Lista_{nome}.pdf");
        try
        {
            PdfGenerator.GerarListaCargo(cargo, colaboradores, cfg, caminho);
        }
        catch (IOException)
        {
            caminho = Path.Combine(pasta, $"Lista_{nome}_{DateTime.Now:HHmmss}.pdf");
            PdfGenerator.GerarListaCargo(cargo, colaboradores, cfg, caminho);
        }
        return caminho;
    }

    /// <summary>Abre o PDF no leitor padrão (se não houver leitor instalado, apenas ignora).</summary>
    public static void Abrir(string caminho)
    {
        try { Process.Start(new ProcessStartInfo(caminho) { UseShellExecute = true }); }
        catch { /* o arquivo já foi salvo */ }
    }
}
