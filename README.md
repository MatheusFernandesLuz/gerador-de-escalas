# Gerador de Escalas

Aplicativo desktop para Windows que monta **escalas de revezamento justas** para equipes e gera o **PDF pronto
para imprimir em livreto**. Funciona 100% offline.

Serve para qualquer equipe que se reveza em eventos que se repetem: recepção, equipe técnica, músicos de uma
orquestra, plantões etc.

**Tecnologias:** C# · .NET 8 · WPF · [QuestPDF](https://www.questpdf.com) · dados em JSON (sem banco de dados)

## Funcionalidades

- **Cadastros simples:** cargos, colaboradores (com telefone e um ou mais cargos) e eventos (dias da semana,
  frequência semanal ou mensal, como "2ª segunda-feira do mês", e horário).
- **Grupos** por evento e cargo, com **exceções por pessoa** (ex.: "não pode no 1º domingo do mês"). O nome do
  grupo é montado automaticamente.
- **Revezamento equilibrado:** grupos do mesmo evento se alternam; dentro do grupo, cada pessoa passa por todas as
  posições e o número de atendimentos fica igual (ou com diferença de no máximo um quando há exceções).
- **Escalas** com posições livres (um local, uma função ou uma voz), que viram as colunas do PDF.
- **PDF em livreto:** capa com logotipo, título, dia, horário e lista de colaboradores com telefone, seguida de até
  3 páginas de escala. Fonte, disposição das tabelas e capa são ajustáveis por escala.
- **Edição manual** da escala antes de gerar o PDF, com destaque das trocas e de conflitos.
- **Verificação antes de gerar:** aponta grupos vazios, escalas sem posições etc., com botão para corrigir.
- **Backup automático diário**, restauração automática se o arquivo de dados for danificado, e
  exportação/importação em `.zip`.

O passo a passo de uso, as regras do revezamento e as opções do PDF estão no **[LEIAME.md](LEIAME.md)**.

## Compilar e executar

Requisitos: Windows e [.NET 8 SDK](https://dotnet.microsoft.com/download). A internet só é necessária na primeira
compilação, para baixar o pacote do QuestPDF.

```bat
dotnet run --project GeradorEscalas.csproj
```

Ou abra `GeradorEscalas.slnx` no Visual Studio 2022.

## Gerar o programa e o instalador

1. Execute `publicar.bat`. O programa fica em `publish\GeradorEscalas.exe`: um único arquivo, que não exige .NET
   instalado no computador de destino.
2. Abra `instalador.iss` no [Inno Setup](https://jrsoftware.org/isinfo.php) (gratuito) e clique em *Compile*.
   O instalador é criado na pasta `instalador`.

## Onde ficam os dados

Em `%AppData%\GeradorRodizio\` (o nome antigo da pasta é mantido para preservar os dados de quem atualiza de
versões anteriores):

- `dados.json`: todos os cadastros;
- `Backups\`: as últimas 30 cópias diárias.

Os dados **não** ficam na pasta do código-fonte, então não vão para o repositório.

## Estrutura do código

| Pasta / arquivo | Conteúdo |
|---|---|
| `Models/Modelos.cs` | Entidades (cargo, colaborador, evento, grupo, escala) e configurações |
| `Services/RodizioEngine.cs` | Cálculo do revezamento |
| `Services/PdfGenerator.cs` | Montagem do PDF (capa e páginas da escala) |
| `Services/DataStore.cs` | Leitura e gravação do JSON, backups, exportação e importação |
| `Services/ArquivoPdf.cs` | Salvamento e abertura do PDF |
| `MainWindow.xaml` | Telas principais |
| `PreviewWindow.xaml` | Edição manual da escala antes do PDF |
| `ExcecoesWindow.cs` | Janela de exceções de um colaborador no grupo |
| `App.xaml` | Tema visual e estilos |

## Licença

O QuestPDF é usado sob a licença **Community**, gratuita para organizações sem fins lucrativos e para empresas com
receita anual bruta abaixo de US$ 1 milhão. Confira os termos atuais em
[questpdf.com/license](https://www.questpdf.com/license/).
