<div align="center">

<img src="src/IpodMediaGrabber/Assets/icon.png" width="128" alt="Ícone do iPod Media Grabber" />

# ✦ iPod Media Grabber ✦

**Cola o link e sai um MP3 limpinho, com todas as tags. Entra na sua biblioteca de audiolivros e sai um M4B sem DRM.**<br/>
*Pro celular, pro som do carro, pro pendrive, pro MP3 player… ou praquele iPod Classic que você nunca largou.*

<sub>✧･ﾟ: *✧･ﾟ:* &nbsp; botões brilhantes · painéis de vidro · azul aqua · 320 kbps &nbsp; *:･ﾟ✧*:･ﾟ✧</sub>

[![Windows](https://img.shields.io/badge/Windows-x64%20%7C%20ARM64-00b4ff?style=for-the-badge&logo=windows&logoColor=white)](#-baixar)
[![macOS](https://img.shields.io/badge/macOS-Apple%20Silicon%20%7C%20Intel-7fd3ff?style=for-the-badge&logo=apple&logoColor=white)](#-baixar)
[![Linux](https://img.shields.io/badge/Linux-x64%20%7C%20ARM64-3ad0c9?style=for-the-badge&logo=linux&logoColor=white)](#-baixar)
<br/>
[![CI](https://github.com/ithalosena/ipod-media-grabber/actions/workflows/ci.yml/badge.svg)](https://github.com/ithalosena/ipod-media-grabber/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia 12](https://img.shields.io/badge/Avalonia-12-8b44ac?style=flat-square)](https://avaloniaui.net/)
[![Licença: GPL-3.0](https://img.shields.io/badge/licen%C3%A7a-GPL--3.0-9be15d?style=flat-square)](LICENSE)
![MP3 320k](https://img.shields.io/badge/MP3-320%20kbps-00c3ff?style=flat-square)
![Melhor visualizado](https://img.shields.io/badge/melhor%20visualizado%20em-1024×768-c0c0c0?style=flat-square)

[English](README.md) · **Português (Brasil)**

<br/>

<img src="docs/screenshot-dark.png" width="760" alt="iPod Media Grabber no tema escuro" />

</div>

---

## ✦ O que ele faz

Duas abas, uma fila:

| | |
|---|---|
| 🎵 **Música** | Cole um link do **YouTube / YouTube Music** (música, álbum, playlist ou a **página de um artista** inteira) e receba **MP3 320 kbps** com as tags certas: título, artista, álbum, artista do álbum, nº da faixa, ano e **capa quadrada**. Toca em qualquer lugar: celular, carro, Winamp, foobar2000, VLC, MusicBee, Plex, iTunes/Apple Music, iPod, aquele MP3 player de pendrive… |
| 📚 **Audiolivro** | Entre na **sua própria conta Audible**, escolha os livros da biblioteca e o app baixa e **remove o DRM dentro do próprio programa** → **M4B** com capítulos, capa, autor, narrador, série e marcado como *audiolivro*. |

Tudo passa por uma única **fila de jobs**: barra de progresso colorida por fase, miniatura com a capa real, cancelar a qualquer momento, **Abrir pasta** ao terminar e um log recolhível lá embaixo.

> ⚖️ Use apenas com conteúdo que você tem direito de baixar: audiolivros que você comprou e vídeos cujo download é permitido. A remoção de DRM é para cópia de uso pessoal; verifique a legislação do seu país.

---

## ✦ Sumário

[O que ele faz](#-o-que-ele-faz) · [Recursos](#-recursos) · [Baixar](#-baixar) · [Compilar](#-compilar-a-partir-do-código) · [Como usar](#-como-usar) · [Dados do app](#-onde-ficam-os-dados) · [Binários externos](#-binários-externos-yt-dlp-ffmpeg-deno) · [Problemas](#-solução-de-problemas) · [Segurança](#-segurança) · [Por dentro](#-por-dentro) · [Licença e créditos](#-licença-e-créditos)

---

## ✦ Recursos

### 🎵 Música: YouTube / YouTube Music → MP3

| | |
|---|---|
| **Entrada** | Um campo de URL; aceita vários links separados por espaço ou linha. Música, vídeo, álbum, playlist ou artista: o app **descobre sozinho** antes de baixar. |
| **Saída** | MP3 CBR **320 kbps**, tags ID3v2.3 (a versão que todo player e som de carro entende). |
| **Títulos limpos** | Some `(Official Video)`, `(Lyric Video)`, `"aspas"` e prefixos tipo `Gravadora presents:`. Canais `Artista - Topic` viram `Artista`. |
| **Um álbum = um álbum** | Todas as faixas recebem o mesmo **artista do álbum**, então participações (`Artista, Convidado`) não quebram o álbum em dez na sua biblioteca. Playlist de vários artistas vira coletânea (`Various Artists` + flag de compilação). |
| **Capas** | Em álbum, todas as faixas recebem a **capa oficial do álbum**. Em vídeo avulso, a miniatura é **recortada em quadrado** (chega de capa 16:9 com tarja preta). |
| **Playlists** | Link de playlist também gera um `.m3u8` na ordem da playlist, que abre no VLC, foobar2000, Winamp, MusicBee ou iTunes (*Arquivo → Biblioteca → Importar Playlist…*). |
| **Discografia** | Cole a **página do artista** (`youtube.com/@artista`, `music.youtube.com/channel/UC…`) e abre uma janela com todos os lançamentos (capa, Álbum / EP / Single, nº de faixas). Marque o que quiser. Singles que já estão num álbum vêm desmarcados. Vai tudo para `<saída>/<Artista>/<Álbum>/…`. |
| **Resiliente** | 2 downloads em paralelo enquanto o anterior converte; faixas instáveis são tentadas de novo sozinhas; uma faixa com erro não derruba o álbum inteiro. |
| **Cookies** (opcional) | Usa o login do seu navegador (Firefox / Chrome / Edge) para conteúdo com restrição de idade, privado ou só Premium. Desligado por padrão. |

<details>
<summary>Organização das pastas</summary>

```
<saída>/<Título>.mp3                                      música avulsa
<saída>/<Playlist>/<nn> - <título>.mp3  + <Playlist>.m3u8 playlist
<saída>/<Álbum>/<nn> - <título>.mp3                       álbum
<saída>/<Artista>/<Álbum>/<nn> - <título>.mp3             discografia
<saída>/Audiolivros/<Autor>/<Título>.m4b                  audiolivro
```

Link de música aberto *dentro* de uma playlist (`watch?v=…&list=…`) baixa só aquela música. Para a playlist inteira use o link `…/playlist?list=…`.
</details>

### 📚 Audiolivro: Audible → M4B

| Etapa | Como |
|---|---|
| **Login** | A página oficial de login da Amazon abre no **seu navegador**, então senha, 2FA/OTP, aprovação por e-mail e captcha acontecem lá. Você cola de volta a URL final e o app registra um "dispositivo" na sua conta (como o Libation faz). Sua senha nunca é vista nem salva. |
| **Biblioteca** | Toda a sua biblioteca, com busca por título / autor / narrador / série e seleção múltipla. |
| **Download** | Pede a licença à Audible e baixa o arquivo AAXC/AAX. |
| **DRM** | Removido **em memória, dentro do app**, com AAXClean usando a chave/IV da licença. Nada de ferramenta externa. |
| **Saída** | **M4B** sem perdas: AAC original sem recompressão, capítulos preservados, capa em alta resolução, autor, narrador, série, ano, editora, descrição, gênero `Audiobook` e `stik = 2`, então os players colocam em *Audiolivros*. Índice no início do arquivo. |

<div align="center">
<img src="docs/screenshot-light.png" width="620" alt="iPod Media Grabber no tema claro" /><br/>
<sub>☀️ Tem tema claro também, com cara de desktop de 2007.</sub>
</div>

---

## ✦ Baixar

Os builds são **autocontidos e em arquivo único**, então não precisa instalar .NET. yt-dlp, ffmpeg e deno são baixados sozinhos no primeiro uso da aba Música.

👉 Pegue o build do seu sistema na página de **[Releases](../../releases/latest)**, ou [compile você mesmo](#-compilar-a-partir-do-código).

<details>
<summary>🪟 <b>Windows</b></summary>

1. `win-x64` para a maioria dos PCs ou `win-arm64` para Snapdragon/ARM.
2. Execute `ipod-media-grabber.exe`.
3. Se o SmartScreen disser *"O Windows protegeu o computador"*: **Mais informações → Executar assim mesmo**. O executável ainda não é assinado.
</details>

<details>
<summary>🍎 <b>macOS</b></summary>

1. `osx-arm64` (Apple Silicon M1/M2/M3/M4…) ou `osx-x64` (Intel). Arraste **`iPod Media Grabber.app`** para *Aplicativos*.
2. Na primeira vez o Gatekeeper bloqueia apps não assinados: botão direito → **Abrir** → **Abrir**, ou:
   ```bash
   xattr -dr com.apple.quarantine "/Applications/iPod Media Grabber.app"
   ```
3. Se o macOS disser que o app "está danificado" ou fechar na hora (Apple Silicon exige assinatura), assine ad-hoc:
   ```bash
   codesign --force --deep --sign - "/Applications/iPod Media Grabber.app"
   ```
   (O `build/publish.sh` já faz isso quando roda num Mac.)
</details>

<details>
<summary>🐧 <b>Linux</b></summary>

1. `linux-x64` ou `linux-arm64`.
2. Dê permissão de execução e rode:
   ```bash
   chmod +x ipod-media-grabber
   ./ipod-media-grabber
   ```
3. Bibliotecas do sistema (normalmente já presentes em desktops): `libfontconfig1 libice6 libsm6 libx11-6 xdg-utils`.
   ```bash
   sudo apt install libfontconfig1 libice6 libsm6 libx11-6 xdg-utils
   ```
   Em Wayland o app roda via XWayland.
</details>

---

## ✦ Compilar a partir do código

Requisito: **.NET SDK 10** ([download](https://dotnet.microsoft.com/download)). Qualquer SO compila para todos os SOs (cross-publish).

```bash
# rodar em modo de desenvolvimento
dotnet run --project src/IpodMediaGrabber

# rodar os testes (offline, sem downloads)
dotnet test

# publicar todos os alvos em ./dist/<rid>
pwsh ./build/publish.ps1        # Windows (PowerShell 7) ou qualquer SO com pwsh
./build/publish.sh              # macOS / Linux (bash)

# ou só alguns
./build/publish.sh osx-arm64 linux-x64
```

<details>
<summary>Comandos <code>dotnet publish</code> diretos</summary>

| Destino | Comando |
|---|---|
| Windows x64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-x64 -o dist/win-x64` |
| Windows ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-arm64 -o dist/win-arm64` |
| macOS Apple Silicon | `dotnet publish src/IpodMediaGrabber -c Release -r osx-arm64 -o dist/osx-arm64` |
| macOS Intel | `dotnet publish src/IpodMediaGrabber -c Release -r osx-x64 -o dist/osx-x64` |
| Linux x64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-x64 -o dist/linux-x64` |
| Linux ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-arm64 -o dist/linux-arm64` |

Ao informar `-r`, o projeto já publica *self-contained* + *single-file* (veja o `.csproj`). Esses comandos não montam o `.app` do macOS; os scripts montam.
</details>

> **Por que .NET 10?** A AudibleApi só é publicada para `net10.0` desde a série 10.x; a última versão para `net8.0` é anterior às mudanças da Audible no fluxo de licença/registro. E o .NET 10 é LTS até 2028.

---

## ✦ Como usar

1. **Pasta de saída** (no topo) → *Escolher…*. Fica salva.
2. **🎵 Música**: cole o link → *Adicionar à fila* (ou Enter). Acompanhe na fila; ao terminar, *Abrir pasta*.
   - Link de artista? Abre uma janela: marque os lançamentos → *Baixar selecionados*.
   - Conteúdo que exige login: *Opções avançadas* → *Usar cookies do navegador* e escolha o navegador em que você está logado no YouTube.
   - Se o YouTube começar a recusar downloads: ⚙️ → *Atualizar yt-dlp*.
3. **📚 Audiolivro**:
   1. Escolha a **região** da sua conta (`us` para audible.com, `uk`, `germany`, `brazil`…).
   2. *Entrar na Audible* → *Abrir no navegador* → faça o login completo na página da Amazon (inclusive código de verificação/captcha, se pedir).
   3. No fim o navegador mostra um **erro / "página não encontrada". É o esperado!** Copie a **URL inteira** da barra de endereço (contém `/ap/maplanding` e `openid.oa2.authorization_code=`), cole no app → *Concluir login*.
   4. A biblioteca carrega. Marque os livros → *Baixar selecionados*.
   - A sessão fica salva; na próxima vez o app reconecta sozinho. *Sair* apaga as credenciais deste computador. O dispositivo continua listado em *Conta → Dispositivos* na Amazon e pode ser removido lá.

---

## ✦ Onde ficam os dados

| SO | Caminho |
|---|---|
| Windows | `%LOCALAPPDATA%\ipod-media-grabber\` |
| macOS | `~/Library/Application Support/ipod-media-grabber/` |
| Linux | `~/.local/share/ipod-media-grabber/` (ou `$XDG_DATA_HOME`) |

```
config.json              preferências (pasta de saída, cookies, navegador, região Audible, aba, tema)
audible-identity.json    tokens do dispositivo Audible: cifrados, mas trate como senha
bin/                     yt-dlp, ffmpeg, ffprobe, deno (baixados automaticamente)
cache/                   temporários de download/decriptação (limpos ao fim de cada job)
logs/AAAA-MM-DD.log      log diário (o mesmo do painel + detalhes de erros)
```

⚙️ → *Dados do app* abre essa pasta.

---

## ✦ Binários externos (yt-dlp, ffmpeg, deno)

No primeiro uso da aba Música o app baixa, para o seu SO/arquitetura, em `bin/`:

| Ferramenta | Fonte |
|---|---|
| yt-dlp | `github.com/yt-dlp/yt-dlp/releases/latest` |
| ffmpeg + ffprobe (Windows) | `github.com/yt-dlp/FFmpeg-Builds` (`win64-gpl` / `winarm64-gpl`, ~190 MB uma única vez) |
| ffmpeg + ffprobe (macOS/Linux) | `ffmpeg.martin-riedl.de` (builds estáticos `amd64` / `arm64`) |
| deno (opcional) | `github.com/denoland/deno/releases/latest`: runtime JavaScript que o yt-dlp usa para resolver os desafios do YouTube |

Se falhar, o app tenta usar cópias no `PATH` (e em `/opt/homebrew/bin`, `/usr/local/bin` no macOS). Senão, o job falha explicando a instalação manual: coloque os executáveis em `bin/`, ou use `winget install yt-dlp.yt-dlp Gyan.FFmpeg DenoLand.Deno` / `brew install yt-dlp ffmpeg deno` / `sudo apt install ffmpeg` + yt-dlp do GitHub.

Para forçar novo download, apague o arquivo correspondente em `bin/`.

---

## ✦ Solução de problemas

| Sintoma | O que fazer |
|---|---|
| "URL inválida…" | Use o link completo (`https://…`) de música, vídeo, playlist ou artista. |
| "A playlist está vazia…" | Não tem itens públicos. Se for privada, ative os cookies do navegador. |
| "O YouTube exige login…" | Ative *Usar cookies do navegador* com um navegador logado. |
| Erro ao ler cookies do Chrome/Edge no Windows | Esses navegadores criptografam os cookies e outros programas não conseguem ler. Feche o navegador e tente de novo, ou entre no YouTube pelo **Firefox** e escolha `firefox`. |
| HTTP 403 / formatos faltando | ⚙️ → *Atualizar yt-dlp*. Confira no log se aparece `[jsc:deno]` (deno encontrado). |
| "ffmpeg/yt-dlp ausentes…" | Sem internet ou GitHub bloqueado: instalação manual (seção acima). |
| Login Audible falha | A região tem que ser a da conta. Faça o login até o fim e cole a URL **inteira** da página final. Contas com 2FA funcionam, porque o código é digitado na página da Amazon. |
| "A Audible negou a licença…" | O título saiu do Plus, é de outra conta/região ou não é baixável. |
| "Falha ao remover o DRM…" | Baixe de novo (arquivo corrompido). Se persistir, *Sair* e entrar de novo para renovar o dispositivo. |
| No Windows, não salva em Músicas/Documentos | O *Acesso controlado a pastas* da Segurança do Windows está ligado. Permita o `ipod-media-grabber.exe` (e o `bin/ffmpeg.exe`) ou escolha outra pasta de saída. |
| Qualquer outra coisa | Veja `logs/` na pasta de dados. Nenhum job com falha derruba o app: ele fica como *Falhou* e a fila continua. |

---

## ✦ Segurança

- **Tokens da Audible cifrados em repouso.** O `audible-identity.json` usa AES-GCM com a chave-mestra no cofre do sistema: **DPAPI** (Windows), **Keychain** (macOS) ou **libsecret** (Linux). Copiar o arquivo para outra máquina/usuário não dá acesso. Sua **senha** da Amazon nunca é salva. Sem cofre disponível (ex.: Linux headless), o app avisa no log e grava em texto puro em vez de impedir o login.
- **Segredos nunca vão para o log.** Código de autorização, tokens e valores de cookie/senha são redigidos antes.
- **A chave de decriptação do audiolivro não toca o disco.** O DRM é removido em memória.
- **Permissões restritas.** No macOS/Linux, identidade, config e logs são `0600`.
- **Falha cedo.** O app confere se consegue gravar na pasta de saída *antes* de baixar. Se a gravação final falhar mesmo assim, o M4B decriptado é preservado e o caminho aparece na mensagem.
- **Downloads só por HTTPS, com verificação.** TLS 1.2/1.3; queda para HTTP por redirecionamento é recusada. **yt-dlp**, **deno** e **ffmpeg do Windows** são conferidos por **SHA-256** contra o checksum oficial da release. O ffmpeg de macOS/Linux (a fonte não publica checksum estável) é validado por HTTPS + tamanho + teste de execução. A extração de .zip é protegida contra *zip slip* e *zip bomb*.

<details>
<summary>Riscos residuais (bom saber)</summary>

- O checksum vem da **mesma origem** (GitHub) do binário, o mesmo modelo de confiança do `yt-dlp -U`. A pasta `bin/` é gravável pelo seu usuário, então um malware rodando como você poderia trocar essas ferramentas, como em qualquer app que usa binários externos.
- O `audible-identity.json` cifrado continua **utilizável por qualquer programa rodando como o seu usuário nesta máquina**. É assim que DPAPI/Keychain funcionam: a cifragem protege contra cópia do arquivo para outro lugar, não contra malware já rodando na sua conta.
</details>

---

## ✦ Por dentro

- **Stack:** .NET 10, Avalonia 12 (Fluent + tema próprio de vidro/aqua, escuro e claro), CommunityToolkit.Mvvm.
- **Fila** (`Jobs/JobQueue.cs`): `Channel<Job>` + worker em `Task.Run`; jobs reportam log/progresso/estado por um `JobContext` que faz o *marshal* para a UI thread. Exceções viram estado *Falhou* com mensagem amigável; cancelar mata a árvore de processos (yt-dlp/ffmpeg) ou cancela o AAXClean.
- **Música** (`Music/MusicJob.cs`, `Music/TrackTags.cs`): sondagem `yt-dlp --flat-playlist -J` (valida a URL, detecta playlist/álbum/artista, conta itens), depois downloads por item (`--playlist-items N`, 2 em paralelo) com metadados via `--print-to-file`. As tags são resolvidas no fim: separação artista/título, votação do artista do álbum (≥75% → esse artista, senão *Various Artists*), e retag do ffmpeg por cópia de stream + capa do álbum. Argumentos vão por `ArgumentList` (sem shell), com a URL depois de `--`.
- **Discografia:** aba `/releases` do canal → cada lançamento sondado (4 em paralelo), sem duplicatas, singles já contidos em álbuns pré-desmarcados → janela de escolha → cada lançamento roda como job de álbum.
- **Audible** (`Audible/`): `EzApiCreator.GetApiAsync` com um `ILoginChoiceEager` que abre o diálogo de login; `GetDownloadLicenseAsync` (ADRM/AAXC, com *fallback* AAX), capítulos via `GetContentMetadataAsync`; `AaxFile.SetDecryptionKey(key, iv)` + `ConvertToMp4aAsync` (sem perdas) + `RelocateMoovAsync`. Widevine/Dolby Atmos nunca é solicitado; o app pede sempre AAC-LC, que toca em tudo.

---

## ✦ Licença e créditos

Licenciado sob a **GNU General Public License v3.0**. Veja [`LICENSE`](LICENSE).

A parte de Audible é construída sobre as bibliotecas open source do ecossistema **[Libation](https://github.com/rmcrackan/Libation)** (GPL-3.0), de **rmcrackan**, **Mbucari** e colaboradores. Muito obrigado! Este app usa as bibliotecas diretamente (via NuGet), sem executar o Libation; o achatamento de capítulos e as tags seguem a lógica do Libation.

| Componente | Uso | Licença |
|---|---|---|
| [AudibleApi](https://github.com/rmcrackan/AudibleApi) | login, biblioteca, licença/chaves de download | **AGPL-3.0** |
| [AAXClean](https://github.com/Mbucari/AAXClean) | AAX/AAXC → M4B, capítulos, tags MP4 | GPL-3.0 |
| [Libation](https://github.com/rmcrackan/Libation) | referência de implementação | GPL-3.0 |
| [Avalonia UI](https://avaloniaui.net/) | interface | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MVVM | MIT |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | download do YouTube (binário externo, baixado em tempo de execução) | Unlicense |
| [FFmpeg](https://ffmpeg.org/) | conversão/tags (binário externo, builds GPL) | GPL |
| [Deno](https://deno.com/) | runtime JS para o yt-dlp (binário externo) | MIT |

**Sobre a AGPL:** a AudibleApi é AGPL-3.0. A GPLv3 (§13) permite combinar com código AGPLv3; o conjunto é distribuído sob a GPL-3.0 e a parte da AudibleApi continua sob a AGPL-3.0 (inclusive a obrigação de oferecer o código-fonte se uma versão modificada dela for oferecida a usuários pela rede). Ao redistribuir binários, disponibilize o código-fonte correspondente.

Não é afiliado a Audible, Amazon, Google/YouTube ou Apple. iPod e iTunes são marcas da Apple Inc. O nome é uma homenagem à época. Os arquivos funcionam em qualquer lugar.

<div align="center">
<br/>
<sub>✧ feito com gradiente brilhante, nostalgia e 320 kbps ✧</sub><br/>
<sub>🎧 &nbsp;·:*¨¨*:·.·:*¨¨*:· &nbsp;🎧</sub>
</div>
