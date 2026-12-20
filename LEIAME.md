# Gerador de Escalas

Programa para Windows (WPF, C# / .NET 8) que monta escalas de revezamento de colaboradores — recepção,
equipe técnica, músicos de uma orquestra, plantões — e gera o PDF por período. Funciona 100% offline.

> A partir da versão 1.2.0 o programa se chama **Gerador de Escalas** (antes: Gerador de Rodízio). A atualização
> mantém os dados, a pasta de instalação e substitui os atalhos antigos.

## Como usar (passo a passo)

Use o menu à esquerda, de cima para baixo:

0. **Início**: resumo do cadastro e os *primeiros passos*, marcados sozinhos conforme os cadastros são feitos
   (o botão de cada passo leva à tela certa).

1. **Cargos**: cadastro dos cargos (ex.: Recepcionista, Músico, Técnico, Coordenador). Ao clicar num cargo aparecem os
   colaboradores dele (20 por página) e o botão *Gerar lista em PDF* (lista simples com nome e telefone).
   **Colaboradores**: nome, telefone (digite só os números; o formato é aplicado sozinho) e os cargos da pessoa
   (pode ter mais de um). A lista é separada por cargo, em seções que abrem e fecham pelo título; quem tem mais de
   um cargo fica na seção da combinação (ex.: "MÚSICO • TÉCNICO") e quem não tem fica em "Sem cargo", no fim.
   Use a busca para achar alguém por nome, cargo ou telefone.
2. **Eventos**: nome, dias da semana (clique nos dias), frequência (toda semana ou 1ª/2ª/.../última do mês) e horário.
   O quadro azul mostra em palavras quando o evento acontece.
3. **Grupos** (página única):
   - *Dados do grupo* (no topo): evento, **quem pode participar** (o cargo) e, se o evento tiver mais de um
     dia, os dias em que o grupo atende. Clique em *Salvar*. O **nome do grupo é automático**: evento • cargo • dia
     (ex.: "Reunião semanal • Recepcionista • Domingo"); grupos iguais que se revezam ganham uma letra ("— A", "— B").
   - *Colaboradores* (abaixo): à esquerda ficam os **disponíveis** (do cargo do grupo); **um clique** no nome inclui a
     pessoa. À direita, **no grupo**, o botão *Exceções* abre uma janela para marcar quando a pessoa não pode
     (ex.: "No 1º domingo do mês"). Colaboradores e exceções são salvos automaticamente.
   Em cada data, revezam-se apenas os grupos daquele dia; um grupo que atende vários dias cobre todos eles
   na mesma semana. Quem não pode numa data por exceção não é escalado nela e atende nas seguintes, para
   manter todos com a mesma quantidade de atendimentos (quando o grupo tem gente sobrando).
4. **Escalas** (cadastro e geração do PDF na mesma tela): escolha a escala na lista à esquerda.
   A lista mostra, para cada escala, o evento e os dias, o período do **último PDF gerado** e um selo quando há
   algo para conferir (vermelho impede gerar; âmbar é só um aviso). Fica na ordem dos dias da semana.
   - **No topo, a barra de gerar**: escolha o período; o quadro mostra quantas datas serão geradas e quantos
     itens há para conferir. Alterações não salvas na escala são salvas antes de gerar.
     - **Gerar PDF**: gera direto com o revezamento automático, salva e abre o arquivo.
     - **Editar escala**: mostra a escala antes, para trocas manuais (células alteradas ficam em amarelo; a mesma
       pessoa duas vezes no dia fica em vermelho). As trocas valem só para aquele PDF.
   - **Abaixo, três abas:**
     - *Grupos e posições*: nome, título da capa, **grupos que participam** (separados por evento; "Marcar todos"
       marca os grupos de um evento) e **posições** — onde ou no quê cada pessoa atende: um local, uma função ou uma voz (adicione uma a uma e ordene com as setas; a ordem
       é a das colunas no PDF). O *Início do ciclo* fica em **Opções avançadas** e normalmente não precisa ser mexido.
     - *Aparência do PDF*: fontes e disposição, salvas na própria escala.
     - *Verificação*: o que conferir antes de gerar, com o botão *Corrigir*.
5. **Configurações**: nome e logotipo da organização, pasta onde os PDFs são salvos (padrão: Downloads) e o botão
   para abrir a pasta dos dados (backup).

O PDF é salvo direto na pasta configurada, sem perguntar, e aberto em seguida.
Antes de gerar, o quadro **Verificação antes de gerar** lista o que pode deixar a escala incompleta (grupo sem
colaboradores, escala sem posições, dias sem grupo, capa sem logotipo...) com o botão *Corrigir* para ir direto ao ponto.

Grupos e escalas têm o botão **Duplicar**, que cria uma cópia (com colaboradores, exceções, posições e disposição do
PDF) para só ajustar o nome e salvar.

Atalhos: **Ctrl+N** novo item e **Ctrl+S** salvar, na tela aberta.
Se você alterar um cadastro e tentar sair dele (outro item, outra tela ou fechar o programa) sem salvar,
o sistema pergunta se deseja salvar as alterações.

## Como o revezamento funciona

- Os grupos do mesmo evento se alternam evento a evento (grupo 1, grupo 2, grupo 1...).
- Dentro do grupo, a cada atendimento cada pessoa avança uma posição (João: Entrada principal →
  Entrada lateral → ... → volta ao início), passando por todas as posições antes de repetir.
- Mais pessoas que posições: quem sobra num dia atende no atendimento seguinte (fila circular), mantendo
  o mesmo número de atendimentos para todos; as posições também giram entre eles.
- Menos pessoas que posições: as primeiras posições da lista (as principais) são sempre ocupadas e ficam sem
  responsável as últimas (aparece "—"). Quem atende continua passando por todas as posições ocupadas.
- **Início do ciclo** (tela Escalas, em *Opções avançadas*): o revezamento é contado a partir dessa data. Mantendo-a fixa,
  o trimestre seguinte continua exatamente de onde o anterior parou. Se mudar pessoas do grupo,
  a sequência é recalculada.
- Ao gerar, o programa avisa se alguém caiu em dois grupos no mesmo dia.

## O PDF

Feito para imprimir em **livreto**: para cada evento, 1 página de capa + 3 páginas de escala (A4 retrato).

- **Capa**: logotipo, nome da organização, título da escala, dia e horário, período e a lista de colaboradores com telefone.
- **Escala**: uma tabela por mês (eventos semanais) com a data e uma posição por coluna.
  Evento de um dia por semana: 3 meses = 1 página; 6 meses = 2 páginas com 3 tabelas; 9 meses = 3 com 3;
  12 meses = 3 com 4.
- **Fonte fixa de 14 pt** em todos os períodos; as linhas são esticadas para ocupar a página toda.
- Eventos com **vários dias por semana** têm mais datas por mês: os meses são distribuídos pela quantidade de
  linhas, usando as 3 páginas (ex.: semestral = 2 meses por página). Se nem assim couber (ex.: anual), o livreto
  passa para **8 páginas** (capa + 7), sempre em múltiplos de 4, sem diminuir a letra.
- Sem fundos escuros, apenas texto e linhas finas, para economizar tinta.

### Aparência do PDF (tela Escalas)

Cada escala guarda suas próprias opções (botão *Restaurar padrão* volta aos valores abaixo):

| Opção | Padrão | Para que serve |
|---|---|---|
| Tamanho da fonte da escala | 14 pt | Reduzido sozinho só se a página não comportar |
| Tabelas lado a lado | 1 | 2 ou 3 meses por linha quando há poucas posições (aproveita a largura) |
| Dias da semana lado a lado | desligado | Eventos com vários dias: cada linha vira uma semana, com uma coluna por dia |
| Esticar as linhas | ligado | Ocupa a página toda |
| Fonte dos nomes / telefones (capa) | 12 / 15 pt | Lista de colaboradores da capa |

Exemplo: escala com 1 posição e 2 dias por semana → ligue *Dias da semana lado a lado* e use *2 por linha*.

## Onde ficam os dados e backup

`%AppData%\GeradorRodizio\dados.json` (arquivo de texto). A pasta mantém o nome antigo de propósito, para quem atualiza da versão 1.1.0 continuar com os mesmos dados.

- **Cópia automática:** a cada dia de uso é guardada uma cópia em `%AppData%\GeradorRodizio\Backups`
  (as últimas 30). Se o arquivo de dados for danificado, o sistema restaura sozinho a cópia mais recente.
- **Exportar backup** (Configurações): gera um `.zip` com todos os dados e o logotipo, para guardar ou levar a
  outro computador.
- **Importar backup** (Configurações): substitui os dados pelos de um `.zip` exportado ou de uma cópia automática
  (`.json`). Os dados atuais são guardados antes, e o programa reinicia.

## Compilar e instalar (no computador de quem desenvolve)

Requisitos: [.NET 8 SDK](https://dotnet.microsoft.com/download) (gratuito). Internet só na primeira
compilação, para baixar o QuestPDF; o programa final não usa internet.

- Testar: `dotnet run`
- Gerar o programa: `publicar.bat` → `publish\GeradorEscalas.exe` (não precisa ter .NET instalado no destino)
- Gerar instalador: abra `instalador.iss` no [Inno Setup](https://jrsoftware.org/isinfo.php) (gratuito) → Compile

## Licenças

QuestPDF usa a licença **Community**, gratuita para organizações sem fins lucrativos / receita anual
abaixo de US$ 1 milhão. Confira os termos atuais em questpdf.com/license.
