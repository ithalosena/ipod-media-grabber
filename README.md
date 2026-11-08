# iPod Media Grabber

App desktop multiplataforma (Windows, macOS, Linux) em C# / Avalonia UI que prepara áudio para iPod/iTunes:

- **Música** — link do YouTube / YouTube Music (música, vídeo **ou** playlist, detectado sozinho) → **MP3 320 kbps, ID3v2.3**, com capa quadrada, título, artista, álbum, nº da faixa (em playlist) e ano.
- **Audiolivro** — login na sua conta **Audible**, lista a biblioteca, você escolhe os livros e o app baixa e **remove o DRM dentro do próprio programa** → **M4B** com capítulos, capa, autor, série, gênero *Audiobook* e marcado como audiolivro (o iTunes/Música e o iPod o colocam em *Audiolivros*).

Tudo passa por uma única **fila de jobs** (fora da UI thread) com log, barra de progresso, cancelamento e botão **Abrir pasta**.

> Use apenas com conteúdo que você tem direito de baixar (seus próprios audiolivros comprados; vídeos cujo download é permitido). A remoção de DRM é para cópia de uso pessoal; verifique a legislação do seu país.

---

## Sumário

- [Recursos](#recursos)
- [Baixar e executar](#baixar-e-executar) — [Windows](#windows) · [macOS](#macos) · [Linux](#linux)
- [Compilar a partir do código](#compilar-a-partir-do-código)
- [Como usar](#como-usar)
- [Onde ficam os dados](#onde-ficam-os-dados)
- [Binários externos (yt-dlp, ffmpeg, deno)](#binários-externos-yt-dlp-ffmpeg-deno)
- [Solução de problemas](#solução-de-problemas)
- [Notas técnicas](#notas-técnicas)
- [Licença e créditos](#licença-e-créditos)

---

## Recursos

### Música (YouTube / YouTube Music)

| Item | Comportamento |
|---|---|
| Entrada | Um campo de URL; aceita vários links separados por espaço/linha. Música/vídeo ou playlist, detectado automaticamente (o app consulta o yt-dlp antes de baixar). |
| Saída | MP3 CBR 320 kbps, tags ID3v2.3 |
| Capa | Thumbnail do vídeo recortada no centro em formato **quadrado** e embutida |
| Tags | título, artista (canais “Artista - Topic” viram “Artista”), álbum (álbum do YouTube Music ou nome da playlist), nº da faixa (posição na playlist), ano |
| Pastas | Playlist → `<saída>/<nome da playlist>/<nº> - <título>.mp3` · Item único → `<saída>/<título>.mp3` |
| Cookies | Checkbox + navegador (chrome / firefox / edge) → `--cookies-from-browser`, para conteúdo que exige login / YouTube Music Premium. Desligado por padrão. |
| Link de música aberto dentro de uma playlist (`watch?v=…&list=…`) | baixa só aquela música. Para a playlist inteira use o link `…/playlist?list=…`. |

Base da chamada ao yt-dlp (o app adiciona `--ffmpeg-location`, `--js-runtimes`, cookies e o modelo de saída):

```
yt-dlp -x --audio-format mp3 --audio-quality 320K --embed-thumbnail --embed-metadata \
       --convert-thumbnails jpg --ppa "ThumbnailsConvertor+ffmpeg_o:… crop quadrado …" \
       --ppa "Metadata+ffmpeg_o:-id3v2_version 3" … \
       -o "<pasta>/%(playlist_title)s/%(playlist_index)s - %(title)s.%(ext)s"
```

### Audiolivro (Audible)

| Etapa | Como |
|---|---|
| Login | Página oficial de login da Amazon no **seu navegador** — senha, código de verificação (OTP/2FA), aprovação por e-mail e captcha são feitos lá. Você cola de volta a URL final e o app registra um “dispositivo” na sua conta (como o Libation faz). |
| Biblioteca | Lista todos os títulos, com filtro por título/autor/narrador/série e seleção múltipla. |
| Download | Pede a licença do título à Audible (AudibleApi), baixa o arquivo AAXC/AAX. |
| DRM | Remove o DRM **no próprio processo** com AAXClean usando a chave/IV da licença — nada de chamar o Libation por fora. |
| Saída | `<saída>/Audiolivros/<Autor>/<Título>.m4b` — AAC original sem recompressão, capítulos preservados (capítulos aninhados são achatados como no Libation), capa em alta resolução, título, autor (artista e artista do álbum), narrador, série (Agrupamento + tags `SERIES`/`PART`), ano, editora, descrição, gênero `Audiobook` e **`stik = 2` (Audiobook)**, índice MP4 movido para o início. |

---

## Baixar e executar

O resultado do `dotnet publish` é **autocontido** (não precisa instalar .NET) e em **arquivo único**. yt-dlp, ffmpeg e deno são baixados sozinhos no primeiro uso da aba Música.

### Windows

1. Use a pasta `dist/win-x64` (PCs comuns) ou `dist/win-arm64` (Snapdragon/ARM).
2. Execute `ipod-media-grabber.exe`.
3. Se o SmartScreen avisar “O Windows protegeu o computador”: **Mais informações → Executar assim mesmo** (o executável não é assinado).

### macOS

1. Use `dist/osx-arm64` (Apple Silicon, M1/M2/M3/M4…) ou `dist/osx-x64` (Intel). Dentro há **`iPod Media Grabber.app`** — arraste para *Aplicativos*.
2. Na primeira vez, o Gatekeeper bloqueia apps não assinados. Clique com o botão direito → **Abrir** → **Abrir**, ou no Terminal:
   ```bash
   xattr -dr com.apple.quarantine "/Applications/iPod Media Grabber.app"
   ```
3. Se o app foi compilado fora de um Mac e o macOS disser que ele “está danificado” ou fechar na hora (Apple Silicon exige assinatura), assine ad-hoc:
   ```bash
   codesign --force --deep --sign - "/Applications/iPod Media Grabber.app"
   ```
   (O `build/publish.sh` já faz isso quando roda num Mac.)

### Linux

1. Use `dist/linux-x64` ou `dist/linux-arm64`.
2. Dê permissão de execução e rode:
   ```bash
   chmod +x ipod-media-grabber
   ./ipod-media-grabber
   ```
3. Dependências de sistema (normalmente já presentes em desktops): `libfontconfig1`, `libice6`, `libsm6`, `libx11-6` (Avalonia/X11) e `xdg-utils` (para abrir pastas e o navegador). Debian/Ubuntu:
   ```bash
   sudo apt install libfontconfig1 libice6 libsm6 libx11-6 xdg-utils
   ```
   Em Wayland o app roda via XWayland.

---

## Compilar a partir do código

Requisitos: **.NET SDK 10** (https://dotnet.microsoft.com/download). Funciona em qualquer um dos três SOs e gera executáveis para todos eles (cross-publish).

```bash
# rodar em modo de desenvolvimento
dotnet run --project src/IpodMediaGrabber

# publicar todos os alvos em ./dist/<rid>
pwsh ./build/publish.ps1        # Windows (PowerShell 7) ou qualquer SO com pwsh
./build/publish.sh              # macOS / Linux (bash)

# ou só alguns
./build/publish.sh osx-arm64 linux-x64
```

Comandos `dotnet publish` equivalentes, por SO de destino:

| Destino | Comando |
|---|---|
| Windows x64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-x64 -o dist/win-x64` |
| Windows ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-arm64 -o dist/win-arm64` |
| macOS Apple Silicon | `dotnet publish src/IpodMediaGrabber -c Release -r osx-arm64 -o dist/osx-arm64` |
| macOS Intel | `dotnet publish src/IpodMediaGrabber -c Release -r osx-x64 -o dist/osx-x64` |
| Linux x64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-x64 -o dist/linux-x64` |
| Linux ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-arm64 -o dist/linux-arm64` |

Ao informar `-r`, o projeto já publica *self-contained* + *single-file* (veja o `.csproj`). Os comandos diretos não montam o `.app` do macOS — use o script para isso.

> **Por que .NET 10 e não .NET 8?** A biblioteca AudibleApi (rmcrackan) só é publicada para `net10.0` desde a série 10.x; a última versão compatível com `net8.0` (9.1.x) é antiga e anterior a mudanças da Audible no fluxo de licenças/registro. Além disso, o suporte do .NET 8 termina em 10/11/2026, enquanto o .NET 10 é LTS até 2028. Avalonia, AAXClean e o restante funcionam igual.

---

## Como usar

1. **Pasta de saída** (topo da janela) → *Escolher…*. Fica salva no `config.json`.
2. **Música**: cole o link → *Adicionar à fila* (ou Enter). Acompanhe na fila (embaixo, à esquerda) e no log (embaixo, à direita). Ao terminar, *Abrir pasta*.
   - Conteúdo com login: marque *Usar cookies do navegador* e escolha o navegador em que você está logado no YouTube.
   - Se o YouTube começar a recusar downloads: *Atualizar yt-dlp*.
3. **Audiolivro**:
   1. Escolha a **região** da sua conta (ex.: `us` para audible.com, `uk`, `germany`, `brazil`…).
   2. *Entrar na Audible* → *Abrir no navegador* → faça o login completo na página da Amazon (inclusive código de verificação/captcha, se pedir).
   3. No fim o navegador mostra um **erro / “página não encontrada” — é o esperado**. Copie a **URL inteira** da barra de endereço (contém `/ap/maplanding` e `openid.oa2.authorization_code=`) e cole no app → *Concluir login*.
   4. A biblioteca carrega. Marque os livros → *Baixar selecionados*.
   - A sessão fica salva; na próxima vez o app reconecta sozinho. *Sair* apaga as credenciais deste computador (o dispositivo continua listado em *Conta → Dispositivos* na Amazon e pode ser removido lá).

---

## Onde ficam os dados

Pasta de dados do app (`ipod-media-grabber/`):

| SO | Caminho |
|---|---|
| Windows | `%LOCALAPPDATA%\ipod-media-grabber\` |
| macOS | `~/Library/Application Support/ipod-media-grabber/` |
| Linux | `~/.local/share/ipod-media-grabber/` (ou `$XDG_DATA_HOME`) |

Conteúdo:

```
config.json              preferências (pasta de saída, cookies, navegador, região Audible, aba)
audible-identity.json    tokens do dispositivo Audible registrado (equivalem a uma senha: não compartilhe)
bin/                     yt-dlp, ffmpeg, ffprobe, deno baixados automaticamente
cache/                   arquivos temporários de download/decriptação (limpos ao fim de cada job)
logs/AAAA-MM-DD.log      log diário (o mesmo do painel + detalhes de erros)
```

Exemplo de `config.json`:

```json
{
  "outputFolder": "C:\\Users\\voce\\Music\\iPod Media Grabber",
  "useBrowserCookies": false,
  "cookieBrowser": "firefox",
  "audibleLocale": "us",
  "selectedTab": 0
}
```

O botão **Dados do app** abre essa pasta.

---

## Binários externos (yt-dlp, ffmpeg, deno)

No primeiro uso da aba Música o app baixa, para o SO/arquitetura atual, e guarda em `bin/`:

| Ferramenta | Fonte |
|---|---|
| yt-dlp | `github.com/yt-dlp/yt-dlp/releases/latest` (`yt-dlp.exe`, `yt-dlp_arm64.exe`, `yt-dlp_macos`, `yt-dlp_linux`, `yt-dlp_linux_aarch64`) |
| ffmpeg + ffprobe (Windows) | `github.com/yt-dlp/FFmpeg-Builds` (`win64-gpl` / `winarm64-gpl`, ~190 MB uma única vez) |
| ffmpeg + ffprobe (macOS/Linux) | `ffmpeg.martin-riedl.de` (builds estáticos `amd64` / `arm64`) |
| deno (opcional) | `github.com/denoland/deno/releases/latest` — runtime JavaScript que o yt-dlp usa para resolver os desafios do YouTube |

Se o download falhar, o app tenta usar cópias já instaladas no `PATH` (e em `/opt/homebrew/bin`, `/usr/local/bin` no macOS). Se não houver, o job falha com uma mensagem explicando a **instalação manual**: baixe os executáveis acima e coloque-os na pasta `bin/` (ou instale pelo gerenciador de pacotes: `winget install yt-dlp.yt-dlp Gyan.FFmpeg DenoLand.Deno`, `brew install yt-dlp ffmpeg deno`, `sudo apt install ffmpeg` + yt-dlp do GitHub).

Para forçar novo download, apague o arquivo correspondente em `bin/`.

---

## Solução de problemas

| Sintoma | O que fazer |
|---|---|
| “URL inválida…” | Use o link completo (`https://…`) de música, vídeo ou playlist. |
| “A playlist está vazia…” | A playlist não tem itens públicos. Se for privada, ative os cookies do navegador. |
| “O YouTube exige login…” | Ative *Usar cookies do navegador* com o navegador logado. |
| Erro ao ler cookies do Chrome/Edge no Windows | Esses navegadores criptografam cookies de forma que programas externos não conseguem ler; feche o navegador e tente de novo, ou faça login no YouTube pelo **Firefox** e escolha `firefox`. |
| HTTP 403 / formatos faltando no YouTube | *Atualizar yt-dlp*. Confira no log se o deno foi encontrado (`[jsc:deno]`). |
| “ffmpeg/yt-dlp ausentes…” | Sem internet ou GitHub bloqueado: faça a instalação manual (seção acima). |
| Login Audible falha | Confira a região (tem que ser a da conta), faça o login até o fim e cole a URL **inteira** da página final. Contas com 2FA funcionam — o código é digitado na página da Amazon. |
| “A Audible negou a licença…” | O título saiu do catálogo Plus, é de outra conta/região, ou não é baixável. |
| “Falha ao remover o DRM…” / “arquivo inválido” | Baixe de novo (arquivo corrompido). Se persistir, *Sair* e entrar novamente para renovar o registro do dispositivo. |
| Qualquer outra coisa | Veja `logs/` na pasta de dados (detalhes completos dos erros). Nenhuma falha de job derruba o app: o job fica como *Falhou* e a fila continua. |

---

## Segurança

- **Tokens da Audible cifrados em repouso.** O `audible-identity.json` é protegido com AES-GCM; a chave-mestra fica no cofre do sistema operacional — **DPAPI** (Windows, atrelado ao seu usuário), **Keychain** (macOS) ou **libsecret** (Linux). Copiar o arquivo para outra máquina/usuário não dá acesso. Sua **senha** da Amazon nunca é salva. Se o sistema não tiver cofre disponível (ex.: Linux headless sem keyring), o app avisa no log e grava em texto puro em vez de impedir o login.
  - Já tinha feito login antes desta versão? O arquivo antigo é texto puro e só vira cifrado conforme os tokens se renovam. Para cifrar tudo de uma vez, clique em **Sair** e entre de novo.
- **Segredos nunca vão para o log.** O código de autorização do login, os tokens da Amazon e valores de cookies/senha são removidos (redigidos) antes de qualquer coisa chegar ao arquivo de log.
- **A chave de decriptação do audiolivro não toca o disco** — a remoção do DRM é feita em memória.
- **Permissões.** No macOS/Linux o `audible-identity.json`, o `config.json` e os logs são gravados como `0600` (só o dono lê). No Windows, a pasta fica no seu perfil e o token está cifrado por DPAPI.
- **Falha cedo, não tarde.** O app confere se consegue gravar na pasta de saída **antes** de baixar, e se a gravação final falhar mesmo assim, o M4B já decriptado é preservado (o caminho aparece na mensagem) em vez de ser descartado.
- **Downloads só por HTTPS, com verificação de integridade.** Todo download é por HTTPS (TLS 1.2/1.3) e uma queda para HTTP por redirecionamento é recusada. O **yt-dlp**, o **deno** e o **ffmpeg do Windows** são conferidos por **SHA-256** contra o checksum oficial da própria release — se não bater, o download é abortado. O ffmpeg de macOS/Linux vem de uma fonte que não publica checksum estável, então é validado por HTTPS + tamanho + teste de execução. A extração dos .zip é protegida contra *zip slip* e tem limite de tamanho (anti *zip bomb*).

**Riscos residuais (seja consciente):**

- A verificação de checksum protege contra download corrompido/adulterado quando os metadados da release estão íntegros, mas o checksum vem da **mesma origem** (GitHub) do binário — uma invasão completa da conta de origem poderia servir binário e checksum maliciosos juntos. É o mesmo modelo de confiança do próprio `yt-dlp -U`. Os binários ficam em `bin/`, pasta gravável pelo seu usuário — malware rodando como você poderia substituí-los, como em qualquer app que usa ferramentas externas. Mantenha o antivírus ativo.
- O `audible-identity.json` cifrado continua **utilizável por qualquer programa rodando como o seu usuário nesta máquina** (é assim que o DPAPI/Keychain funciona). A cifragem protege contra cópia do arquivo para outro lugar, não contra malware já rodando na sua conta.
- A remoção de DRM destina-se a cópia de uso pessoal dos seus próprios audiolivros. Verifique a legislação do seu país.

## Notas técnicas

- **Stack**: .NET 10, Avalonia 12 (Fluent), CommunityToolkit.Mvvm.
- **Fila** (`Jobs/JobQueue.cs`): `Channel<Job>` com um worker em `Task.Run`; jobs reportam log/progresso/status por um `JobContext` que faz o *marshal* para a UI thread. Exceções viram estado *Falhou* com mensagem amigável; cancelamento mata a árvore de processos (yt-dlp/ffmpeg) ou cancela a operação do AAXClean.
- **Música** (`Music/MusicJob.cs`): primeiro uma sondagem `yt-dlp --flat-playlist -J` (valida a URL, detecta playlist, conta itens, detecta playlist vazia), depois o download com `--newline` cuja saída é interpretada para progresso por faixa. Argumentos são passados sem shell (`ArgumentList`), e a URL vai depois de `--`.
- **Audible** (`Audible/`): `EzApiCreator.GetApiAsync` com um `ILoginChoiceEager` que abre o diálogo de login; tokens persistidos em `audible-identity.json`; `GetDownloadLicenseAsync` (ADRM/AAXC, com *fallback* AAX da própria lib), capítulos conferidos via `GetContentMetadataAsync`; `AaxFile.SetDecryptionKey(key, iv)` + `ConvertToMp4aAsync` (cópia sem perdas) + `RelocateMoovAsync`.
- Conteúdo Widevine/Dolby Atmos não é solicitado — o app pede sempre o AAC-LC com DRM ADRM, que é o que o iPod toca.

---

## Licença e créditos

Este projeto é licenciado sob a **GNU General Public License v3.0** — veja [`LICENSE`](LICENSE).

A parte de Audible é construída sobre as bibliotecas open source do ecossistema **[Libation](https://github.com/rmcrackan/Libation)** (GPL-3.0), de **rmcrackan** e **Mbucari** e colaboradores — muito obrigado. Este app usa as bibliotecas diretamente (via NuGet), sem executar o Libation; a lógica de achatamento de capítulos e de tags segue a do Libation.

| Componente | Uso | Licença |
|---|---|---|
| [AudibleApi](https://github.com/rmcrackan/AudibleApi) (rmcrackan) | login, biblioteca, licença/chaves de download | **AGPL-3.0** |
| [AAXClean](https://github.com/Mbucari/AAXClean) (Mbucari) | decriptação AAX/AAXC → M4B, capítulos, tags MP4 | GPL-3.0 |
| [Libation](https://github.com/rmcrackan/Libation) | referência de implementação | GPL-3.0 |
| [Avalonia UI](https://avaloniaui.net/) | interface | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MVVM | MIT |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | download do YouTube (binário externo, baixado em tempo de execução) | Unlicense |
| [FFmpeg](https://ffmpeg.org/) | conversão/tags (binário externo; builds GPL) | GPL |
| [Deno](https://deno.com/) | runtime JS para o yt-dlp (binário externo) | MIT |

**Sobre a AGPL**: a AudibleApi é AGPL-3.0. A GPLv3 (seção 13) permite combinar o programa com código AGPLv3; o conjunto é distribuído sob a GPL-3.0, e a parte da AudibleApi continua regida pela AGPL-3.0 (inclusive a obrigação de oferecer o código-fonte se uma versão modificada dela for oferecida a usuários pela rede). Ao redistribuir binários deste app, disponibilize o código-fonte correspondente.

Este projeto não é afiliado a Audible, Amazon, Google/YouTube ou Apple. iPod e iTunes são marcas da Apple Inc.
