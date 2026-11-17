# Velar Browser

Navegador leve para **Windows e Android**, com bloqueio de anúncios e
rastreadores no estilo Brave Shields/AdGuard e baixo consumo de RAM. Usa os
motores já presentes no sistema — WebView2 no Windows e WebView no Android — em
vez de embarcar um Chromium completo.

- Site de referência de recursos: https://brave.com/pt-br/
- Interface em português do Brasil, tema segue o sistema (com opção manual).
- Sem telemetria, sem contas e sem servidores próprios.

## Recursos

### Windows (`pc/`)

- Abas com título, indicador de carregamento, nova aba, fechar e trocar.
- Barra de endereço com detecção de URL vs. busca (Google padrão; DuckDuckGo,
  Bing e Brave nas configurações), HTTPS-only opcional. Falhas passageiras de
  navegação são tentadas de novo antes de mostrar a página de erro.
- Voltar, avançar, recarregar, início e página de nova guia no estilo Brave:
  relógio e data, saudação com nome editável, clima (Open-Meteo) com cidade,
  busca com chips de mecanismo (Padrão, Google, Duck, Bing, Brave), linha
  "Ferramentas de IA", grade de apps do Google, atalhos (YouTube, Google,
  GitHub) e painel de personalização (plano de fundo foto/escuro/claro).
- Barra de favoritos abaixo da barra de endereço, com favoritos, "Todos os
  favoritos" e opção "Sempre mostrar a barra de favoritos" (menu de contexto e
  Configurações › Aparência).
- Velar Shields: bloqueio de rede com EasyList/EasyPrivacy, filtragem cosmética
  genérica e por domínio, contador por aba e total, liga/desliga por site,
  recarregar ao alternar.
- Histórico, favoritos e downloads com progresso e cancelamento.
- Abas laterais no estilo Brave, com favicons, barra "presa" ou "solta"
  (recolhida) e alternância para abas no topo (`Ctrl+Shift+E`). Arraste o
  divisor para ajustar a largura (memorizada); abaixo de 150 px a barra vira só
  ícones, e o mesmo ajuste está no slider de Configurações › Início e abas
  (64–420 px).
- Ao inicializar: página de nova guia, abas da sessão anterior ou sites
  personalizados (um por linha). Abas privadas nunca são salvas nem reabertas.
- Aba privada com perfil WebView2 temporário e isolado.
- Hibernação de abas inativas (nunca, 5, 15, 30 ou 60 minutos) e nível de
  memória baixo do WebView2 para reduzir RAM.
- Senhas e preenchimento automático do WebView2 (oferecer para salvar e
  preencher logins), com opção em Configurações › Dados.
- Configurações em seções (Aparência, Início e abas, Busca, Escudo, Favoritos,
  Extensões, Dados, Sobre) com tema claro/escuro/sistema, modo compacto de abas
  (somente ícones), cor de destaque (verde, azul, violeta, laranja, rosa ou
  cinza) e restauração dos padrões.
- Importação de favoritos de outros navegadores (Chrome, Edge, Brave, Firefox)
  a partir do perfil detectado ou de um arquivo HTML exportado.
- Extensões do Chromium: instalação pela Chrome Web Store (ID da extensão) ou
  por pasta descompactada, com cartões no estilo Brave (ícone, nome, versão,
  descrição), ativar/desativar, remover e "Saiba mais" na loja. As ativas
  aparecem na barra de ferramentas e abrem um painel estilo Brave com versão,
  descrição, interruptor "Extensão ativada", Configurações e Remover. As
  extensões permanecem instaladas entre reinícios.
- Atalhos: `Ctrl+T`, `Ctrl+W`, `Ctrl+L`, `Ctrl+R`, `F5`, `Ctrl+D`, `Ctrl+Tab`,
  `Ctrl+Shift+E`, `Ctrl+,`.

### Android (`android/`)

- Abas com título, fechar, trocar e nova aba privada.
- Barra de endereço com busca (Google/DuckDuckGo/Bing), voltar, avançar,
  recarregar e menu.
- Página inicial com busca e atalhos; favoritos aparecem como atalhos.
- Velar Shields com as mesmas listas, contador, painel com escudo por site.
- Histórico, favoritos (SQLite), downloads via DownloadManager, abas privadas e
  hibernação de abas.
- Tema claro/escuro/sistema aplicado também à página de nova aba, com página
  de erro amigável e "tentar novamente".
- Menu com acesso direto aos downloads do sistema (DownloadManager).
- Layout com insets do sistema (Android 15/16 edge-to-edge): faixa de abas e
  barras sempre acessíveis abaixo da barra de status.

## O que não faz parte da v1

VPN, carteira/BAT, recompensas, Leo AI, Tor, sincronização entre dispositivos e
notícias/playlists. O Velar não é um fork do Chromium; extensões funcionam apenas
no Windows (WebView2) e dependem do suporte do motor — no Android o WebView não
carrega extensões. Recursos que exigem patches no motor ou serviços externos
ficam fora do escopo.

## Artefatos

Após rodar o build:

- `dist/win-x64/VelarBrowser.exe` — app self-contained (mantenha as pastas
  `Assets` e `Filters` ao lado do executável).
- `dist/VelarBrowser-win-x64.zip` — pacote do app Windows pronto para extrair.
- `dist/VelarBrowser-android.apk` — APK de release assinado, `minSdk 26`
  (Android 8.0+) e `targetSdk 35`.

No Windows, extraia o zip e execute `VelarBrowser.exe`. No Android, instale o
APK permitindo "instalar apps desconhecidos" para o gerenciador de arquivos.

## Compilar

Pré-requisitos nesta máquina/ambiente:

- Windows com PowerShell.
- .NET SDK 10 (o projeto usa `net10.0-windows`).
- Node.js 20+ (apenas para gerar o pacote de filtros).
- JDK 21, Android SDK 35 e build-tools 35.0.0 (ou ajuste os caminhos em
  `android/gradle.properties` e `android/local.properties`).
- Git Bash opcional (scripts auxiliares).

Build completo:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-all.ps1
```

Builds individuais:

```powershell
# Windows: compila filtros se preciso, roda testes, publica single-file em dist/win-x64
powershell -ExecutionPolicy Bypass -File scripts/build-pc.ps1

# Android: roda testes JVM e gera dist/VelarBrowser-android.apk assinado
powershell -ExecutionPolicy Bypass -File scripts/build-android.ps1
```

### Filtros

O pacote não é versionado. `scripts/build-pc.ps1` compila as listas quando
`filters/out/pack/hosts.txt` não existe:

```bash
cd filters
node src/compile.mjs          # baixa EasyList + EasyPrivacy e compila
node src/compile.mjs --offline  # recompila usando filters/cache
```

Os SHA-256 e a data de geração ficam em `filters/out/pack/meta.json` e são
exibidos no painel do escudo e nas configurações.

### Assinatura Android

O APK de release usa o keystore em `android/keystore/ntplayone-release.keystore`
(alias `ntplayone`). O keystore e o arquivo `android/local.properties` são
**ignorados pelo git** e nunca devem ser comitados. O script
`scripts/build-android.ps1` copia o keystore do kit de ferramentas local e
preenche `local.properties` com `sdk.dir`, `velar.keystore`, `velar.keyAlias`,
`velar.storePassword` e `velar.keyPassword` a partir do arquivo de senha
externo. Para outra máquina, defina essas propriedades manualmente.

## Privacidade

- Nenhuma chamada de rede própria do app, telemetria ou analytics.
- As listas são compiladas no build e consultadas localmente.
- Histórico e favoritos ficam no banco local do app.
- Abas privadas não gravam histórico; no Windows usam um perfil WebView2
  temporário. No Android os cookies/cache são limpos ao fechar a última aba
  privada (isso afeta todas as abas, ver limitações).

## Testes e verificação

- Windows: 24 testes unitários .NET (`dotnet test`) e smoke test com WebView2
  real (`VelarBrowser.exe --smoke <url> <dir> --pack <dir>`), que grava
  `smoke.json` e `smoke.png`.
- Android: 17 testes JVM (`UrlResolver`, `RulesMatcher`, `TabManager`), build de
  release assinado verificado com `apksigner`/`aapt` e testes manuais em emulador
  Pixel 5 (API 35): navegação, abas (criar/trocar/fechar), escudo com contador e
  painel, histórico, favoritos, download de PDF via DownloadManager e temas.
- O bloqueio de rede foi verificado no WebView2 com uma página de teste
  (`tests/pages/ad-test.html`) e pacote de fixture.

## Limitações conhecidas

- Não é um fork do Chromium: recursos dependentes do motor (ex.: certos tipos de
  extensão, sincronização, Tor) não existem.
- Anúncios servidos pelo mesmo domínio da página (first-party) podem não ser
  bloqueados; as listas cobrem principalmente terceiros. A filtragem cosmética
  cobre seletores conhecidos.
- Android: `WebResourceRequest` não expõe o tipo do recurso, então regras com
  opções `script`/`image`/`xmlhttprequest` são ignoradas; host, literal, regex e
  domínio continuam funcionando.
- Android: o modo privado compartilha cookies até o fechamento da última aba
  privada; a limpeza final afeta todas as abas abertas.
- Android: não há restauração de abas após o processo ser encerrado.
- Android: em API 26–28 sem permissão de armazenamento, downloads usam a pasta
  privada do app em vez de `Downloads`.
- Extensões: dependem do suporte do WebView2 (Edge) e não estão disponíveis no
  Android, cujo WebView não carrega extensões.
- Android: validado em emulador Pixel 5 (API 35) — abas, escudo, histórico,
  favoritos, downloads, configurações e temas — mas não em aparelho físico.
- A medição de RAM com 3 abas (metas de 350 MB/250 MB) não foi automatizada;
  o smoke do Windows registra a memória de uma aba.
- PC: o executável single-file depende das pastas `Assets` e `Filters` ao lado;
  distribua o zip, não apenas o `.exe`.

## Estrutura

```
filters/       compilador Node das listas (build-time)
pc/            WPF + WebView2 (Windows)
android/       Kotlin + WebView (Android)
shared-tests/  casos-golden de URLs e seletores
tests/pages/   páginas de teste de bloqueio
scripts/       build-pc.ps1, build-android.ps1, build-all.ps1
docs/          spec e plano de implementação
```

## Licenças

Consulte [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). O pacote de filtros
compilado é derivado de EasyList/EasyPrivacy e é distribuído sob GPL-3.0.
