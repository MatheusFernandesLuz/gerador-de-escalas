using System.IO;
using System.IO.Compression;
using System.Text.Json;
using GeradorEscalas.Models;

namespace GeradorEscalas.Services;

/// <summary>Persistência local em arquivo JSON (texto) em %AppData%\GeradorRodizio.</summary>
public static class DataStore
{
    public static string Pasta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GeradorRodizio");   // nome antigo mantido de propósito: preserva os dados de quem já usa

    static string Arquivo => Path.Combine(Pasta, "dados.json");

    /// <summary>Cópias automáticas diárias (as últimas 30 são mantidas).</summary>
    public static string PastaBackups => Path.Combine(Pasta, "Backups");
    const int DiasDeBackup = 30;

    /// <summary>Mensagem para mostrar ao abrir (ex.: dados restaurados de uma cópia de segurança).</summary>
    public static string? AvisoInicial { get; private set; }

    /// <summary>Pasta Downloads do usuário (respeita a pasta redirecionada, ex.: OneDrive ou outro disco).</summary>
    public static string PastaDownloads
    {
        get
        {
            try
            {
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");   // FOLDERID_Downloads
                if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var ptr) == 0)
                {
                    var caminho = System.Runtime.InteropServices.Marshal.PtrToStringUni(ptr);
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(ptr);
                    if (!string.IsNullOrWhiteSpace(caminho)) return caminho;
                }
            }
            catch { /* usa o caminho padrão abaixo */ }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid rfid,
                                           uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    /// <summary>Pasta onde o PDF será salvo: a configurada, ou Downloads se vazia ou inexistente.</summary>
    public static string PastaPdf(Configuracao cfg) =>
        !string.IsNullOrWhiteSpace(cfg.PastaPdf) && Directory.Exists(cfg.PastaPdf) ? cfg.PastaPdf : PastaDownloads;

    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true };

    public static Dados Carregar()
    {
        try
        {
            if (File.Exists(Arquivo))
            {
                var dados = JsonSerializer.Deserialize<Dados>(File.ReadAllText(Arquivo)) ?? new Dados();
                BackupDiario();
                return Migrar(dados);
            }
        }
        catch
        {
            // Arquivo danificado: guarda uma cópia dele e tenta a cópia de segurança mais recente.
            try { File.Copy(Arquivo, Arquivo + ".corrompido-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); }
            catch { /* ignora */ }

            foreach (var copia in CopiasAutomaticas())
            {
                try
                {
                    var dados = JsonSerializer.Deserialize<Dados>(File.ReadAllText(copia));
                    if (dados == null) continue;
                    AvisoInicial = "O arquivo de dados estava danificado. Foram restaurados os dados da cópia de segurança de " +
                                   File.GetLastWriteTime(copia).ToString("dd/MM/yyyy") + ".";
                    return Migrar(dados);
                }
                catch { /* tenta a próxima */ }
            }
            AvisoInicial = "O arquivo de dados estava danificado e não havia cópia de segurança. O sistema começou vazio " +
                           "(o arquivo danificado foi guardado na pasta dos dados).";
        }
        return new Dados();
    }

    static IEnumerable<string> CopiasAutomaticas() =>
        Directory.Exists(PastaBackups)
            ? Directory.GetFiles(PastaBackups, "dados_*.json").OrderByDescending(f => f)
            : Enumerable.Empty<string>();

    /// <summary>Uma cópia do arquivo de dados por dia de uso; apaga as mais antigas que 30 cópias.</summary>
    static void BackupDiario()
    {
        try
        {
            Directory.CreateDirectory(PastaBackups);
            var destino = Path.Combine(PastaBackups, $"dados_{DateTime.Today:yyyy-MM-dd}.json");
            if (!File.Exists(destino)) File.Copy(Arquivo, destino);
            foreach (var antiga in CopiasAutomaticas().Skip(DiasDeBackup)) File.Delete(antiga);
        }
        catch { /* o backup nunca impede o uso do sistema */ }
    }

    /// <summary>Exporta todos os dados (e o logotipo) num arquivo .zip, para guardar ou levar a outro computador.</summary>
    public static void Exportar(Dados dados, string arquivoZip)
    {
        if (File.Exists(arquivoZip)) File.Delete(arquivoZip);
        using var zip = ZipFile.Open(arquivoZip, ZipArchiveMode.Create);
        var entrada = zip.CreateEntry("dados.json");
        using (var w = new StreamWriter(entrada.Open()))
            w.Write(JsonSerializer.Serialize(dados, Opcoes));
        var logo = dados.Config.CaminhoLogo;
        if (!string.IsNullOrWhiteSpace(logo) && File.Exists(logo))
            zip.CreateEntryFromFile(logo, "logo" + Path.GetExtension(logo).ToLowerInvariant());
    }

    /// <summary>
    /// Substitui os dados atuais pelos de um backup (.zip exportado ou .json de cópia automática).
    /// Antes, guarda os dados atuais na pasta de backups. Lança exceção se o arquivo não for válido.
    /// </summary>
    public static void Importar(string arquivo)
    {
        Dados dados;
        byte[]? logo = null;
        string extLogo = ".png";
        bool ehZip = Path.GetExtension(arquivo).Equals(".zip", StringComparison.OrdinalIgnoreCase);

        if (ehZip)
        {
            using var zip = ZipFile.OpenRead(arquivo);
            var entrada = zip.GetEntry("dados.json") ?? throw new InvalidDataException("O arquivo não contém dados do Gerador de Escalas.");
            using (var r = new StreamReader(entrada.Open()))
                dados = JsonSerializer.Deserialize<Dados>(r.ReadToEnd()) ?? throw new InvalidDataException("Dados vazios.");
            var entradaLogo = zip.Entries.FirstOrDefault(e => e.Name.StartsWith("logo", StringComparison.OrdinalIgnoreCase));
            if (entradaLogo != null)
            {
                using var ms = new MemoryStream();
                using (var st = entradaLogo.Open()) st.CopyTo(ms);
                logo = ms.ToArray();
                extLogo = Path.GetExtension(entradaLogo.Name);
            }
        }
        else
        {
            dados = JsonSerializer.Deserialize<Dados>(File.ReadAllText(arquivo)) ?? throw new InvalidDataException("Dados vazios.");
        }

        Directory.CreateDirectory(PastaBackups);
        if (File.Exists(Arquivo))
            File.Copy(Arquivo, Path.Combine(PastaBackups, $"antes_da_importacao_{DateTime.Now:yyyy-MM-dd_HHmmss}.json"), true);

        if (logo != null)
        {
            var destino = Path.Combine(Pasta, "logo" + extLogo.ToLowerInvariant());
            File.WriteAllBytes(destino, logo);
            dados.Config.CaminhoLogo = destino;
        }
        else if (ehZip || !File.Exists(dados.Config.CaminhoLogo))
        {
            dados.Config.CaminhoLogo = "";
        }

        Salvar(Migrar(dados));
    }

    /// <summary>Converte dados de versões antigas (ex.: cargo em texto vira um cargo cadastrado).</summary>
    static Dados Migrar(Dados dados)
    {
        foreach (var c in dados.Colaboradores)
        {
            var nome = c.CargoLegado?.Trim();
            c.CargoLegado = null;
            if (string.IsNullOrEmpty(nome)) continue;

            var cargo = dados.Cargos.FirstOrDefault(x => string.Equals(x.Nome, nome, StringComparison.CurrentCultureIgnoreCase));
            if (cargo == null) dados.Cargos.Add(cargo = new Cargo { Nome = nome });
            if (!c.CargoIds.Contains(cargo.Id)) c.CargoIds.Add(cargo.Id);
        }
        NomeGrupo.Atualizar(dados);   // grupos passam a ter nome automático (evento • cargo • dia)
        return dados;
    }

    public static void Salvar(Dados dados)
    {
        Directory.CreateDirectory(Pasta);
        var temp = Arquivo + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(dados, Opcoes));
        File.Move(temp, Arquivo, true);
    }
}
