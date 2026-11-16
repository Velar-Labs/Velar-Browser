# Velar Browser — Design (v1)

Data: 2026-11-16
Status: aprovado pelo usuário (fases 1–4)

## 1. Objetivo

Entregar um navegador leve para Windows e Android, com identidade própria (Velar
Browser), bloqueio de anúncios e rastreadores no estilo do AdGuard/Brave Shields
e consumo de RAM baixo, usando os motores já presentes no sistema:

- Windows: WebView2 (Chromium/Edge instalado no sistema).
- Android: WebView do sistema.

Não é um fork do Chromium. Recursos que dependem de patches no motor ou de
serviços externos (VPN, carteira/BAT, recompensas, Leo AI, Tor, sincronização,
notícias, playlists, loja de extensões) ficam fora da v1.

## 2. Requisitos funcionais

### Navegação
- FR-01 Abas: nova, fechar, trocar, indicador de carregamento, título e favicon.
- FR-02 Barra de endereço: detectar URL vs. busca; Google como padrão; opções
  DuckDuckGo e Bing nas configurações.
- FR-03 Controles: voltar, avançar, recarregar/parar, início.
- FR-04 Página inicial: busca + atalhos dos sites mais visitados.
- FR-05 Menu de contexto básico: abrir link em nova aba, copiar link, recarregar.
- FR-06 Downloads: iniciar, progresso, cancelar, abrir arquivo/pasta.

### Velar Shields
- FR-07 Bloquear requisições de anúncios/rastreadores com listas EasyList e
  EasyPrivacy compiladas offline.
- FR-08 Filtragem cosmética: esconder elementos de anúncio por seletor CSS
  genérico e por domínio.
- FR-09 Contador de bloqueios por site e total; painel do escudo mostra o que
  foi bloqueado nesta página.
- FR-10 Liga/desliga por site (persistente) e allowlist.
- FR-11 HTTPS-only: atualizar navegação `http://` para `https://`; se falhar,
  mostrar erro amigável com opção de carregar a versão http.
- FR-12 Recarregar a página ao alternar o escudo.

### Privacidade
- FR-13 Aba privada: sem histórico; no PC usa perfil WebView2 temporário e
  isolado; no Android limpa cookies/cache ao encerrar a sessão privada.
- FR-14 Limpar dados: histórico, cookies/cache, favoritos (com confirmação).
- FR-15 Nenhuma telemetria ou chamada de rede própria do app.

### Organização
- FR-16 Histórico: registrar navegação (exceto privada), pesquisar, apagar item
  e limpar tudo. Limite de 5.000 entradas no PC.
- FR-17 Favoritos: adicionar/remover/abrir.
- FR-18 Configurações: tema (sistema/claro/escuro), buscador, escudo padrão,
  HTTPS-only, tempo de hibernação de abas, limpar dados, versão das listas,
  sobre.
- FR-19 Economia de RAM: hibernar abas inativas após 15 min (opções: nunca,
  5, 15, 30, 60 min). Ao reativar, recarregar a URL.

## 3. Requisitos não funcionais

- NFR-01 PC: RAM < 350 MB com 3 abas leves após 60 s; meta de inicialização
  fria < 3 s.
- NFR-02 Android: RAM < 250 MB com 3 abas leves; inicialização < 2 s.
- NFR-03 Custo de decisão de bloqueio < 0,5 ms por requisição no caso comum
  (consulta a HashSet).
- NFR-04 Sem dependências de runtime além do WebView do sistema; `.exe`
  self-contained.
- NFR-05 UI em pt-BR; tema segue o sistema por padrão.
- NFR-06 Acessibilidade básica: foco visível, atalhos de teclado no PC,
  contraste adequado.

## 4. Arquitetura

```
velar-browser/
  filters/                 # compilador Node (build-time)
    src/compile.mjs
    cache/                 # listas baixadas + SHA-256 (não versionar)
    out/                   # blocklist.json, cosmetic.json, meta.json
    test/
  pc/                      # .NET 10 / WPF / WebView2
    VelarBrowser.sln
    src/VelarBrowser/
    tests/VelarBrowser.Tests/
  android/                 # Kotlin / WebView
    app/src/main/java/...
    app/src/test/java/...
  shared-tests/            # casos-golden de URLs/seletores
  scripts/                 # build e empacotamento
  docs/
```

### Componentes do PC
- `BrowserWindow` (WPF): chrome customizado, faixa de abas, toolbar, painéis.
- `TabManager`: ciclo de vida das abas, hibernação e restauração.
- `BrowserTab`: hospeda um `WebView2`, título/favicon/URL, histórico de navegação.
- `ShieldService`: intercepta requisições, consulta `RuleStore`, bloqueia,
  conta e persiste estatísticas.
- `CosmeticInjector`: injeta CSS no documento conforme host.
- `NavigationService`: resolve URL vs. busca, HTTPS-only, tratamento de erros.
- `ProfileStore`: JSON em `%LOCALAPPDATA%\VelarBrowser`.
- `SettingsWindow`, `HistoryPanel`, `BookmarksPanel`, `DownloadsPanel`.

### Componentes do Android
- `MainActivity`: faixa de abas, toolbar, container de WebView, progresso.
- `TabManager`/`BrowserTab`: WebView por aba, hibernação.
- `ShieldWebViewClient`: `shouldInterceptRequest` + bloqueio, contadores.
- `CosmeticInjector`: CSS via `evaluateJavascript`.
- `BrowserDatabase` (SQLiteOpenHelper): histórico, favoritos, sites.
- `SettingsActivity`, `HistoryActivity`, `BookmarksActivity`.
- Tema via recursos `values`/`values-night`; override manual.

## 5. Bloqueio (Velar Shields)

### Compilação offline
1. Baixar EasyList e EasyPrivacy (build), registrar URL, data e SHA-256.
2. Parsear:
   - Rede: `||host^`, `|url`, curingas `*`, separador `^`, opções
     (`third-party`, `script`, `image`, `domain=`, etc.) e exceções `@@`.
   - Cosmético: `##seletor`, `dominio##seletor`, exceções `#@#`; ignorar
     filtros procedurais (`:has-text`, `:xpath`, etc.).
3. Gerar pacote compacto:
   ```json
   {
     "version": 1,
     "generatedAt": "ISO-8601",
     "sources": [{"name": "...", "url": "...", "sha256": "...", "license": "GPL-3.0"}],
     "hosts": ["doubleclick.net"],
     "patterns": [{"regex": "...", "thirdParty": true, "types": ["script"]}],
     "exceptions": {"hosts": ["..."], "patterns": ["..."]},
     "cosmetic": {"generic": ["..."], "byDomain": {"exemplo.com": ["..."]}}
   }
   ```
4. Validar tamanho e tempo de carga; falhar o build se o pacote estiver vazio.

### Runtime
- PC: `CoreWebView2.AddWebResourceRequestedFilter("*", All)`; handler consulta
  exceções, allowlist do site e `RuleStore`; bloqueado retorna HTTP 403 com
  corpo curto. Tipos de recurso disponíveis no WebView2 são respeitados.
- Android: `shouldInterceptRequest`; tipos de recurso não são expostos, então
  opções de tipo são ignoradas (documentado); retorno 403 vazio para bloqueados.
- Contadores: por carregamento de página e total diário; reset ao navegar.
- Cosmético: CSS com regras genéricas + do host, aplicado cedo no documento
  (PC via script de documento; Android via `onPageFinished` e reaplicação).
- Listas embutidas no app; atualização somente por nova versão na v1.

### Limitações conhecidas
- Anúncios first-party e alguns formatos (ex.: parte dos anúncios do YouTube)
  podem passar; bloqueio 100% exigiria patches no motor.
- Sites com anti-adblock podem exibir avisos.
- Android ignora opções de tipo de recurso.

## 6. Interface

### PC
- Janela com chrome customizado (minimizar/maximizar/fechar).
- Faixa de abas horizontal com botão "+" e fechar por aba.
- Toolbar: voltar, avançar, recarregar/parar, início, endereço, escudo, menu.
- Painel do escudo: contador, toggle do site, lista de categorias bloqueadas.
- Painéis deslizantes para histórico, favoritos e downloads; janela de
  configurações.
- Tema claro/escuro: padrão do sistema (registro `AppsUseLightTheme`),
  override manual.

### Android
- Layout vertical: faixa de abas, toolbar, progresso, WebView.
- Escudo na toolbar com contador; menu com histórico, favoritos, downloads,
  nova aba privada, configurações.
- Tema `values`/`values-night`; override manual com recriação da Activity.

## 7. Dados e armazenamento

PC (`%LOCALAPPDATA%\VelarBrowser`):
- `settings.json`, `history.json`, `bookmarks.json`, `site_settings.json`.
- WebView2 user data em `WebView2\`; perfil privado em `%TEMP%\VelarPrivate\`.
- Logs locais opcionais, sem envio.

Android:
- SQLite `velar.db`: `history`, `bookmarks`, `site_settings`.
- `SharedPreferences`: configurações e contadores.
- Dados do WebView no diretório do app.

## 8. Erros e resiliência

- WebView2 ausente: tela com instruções e link oficial; app não quebra.
- Falha de navegação: página de erro local com "tentar de novo".
- Lista ausente/corrompida: abre com escudo desativado e aviso.
- Escrita de dados: gravação atômica (arquivo temporário + rename) no PC.
- Crash: log local; sem telemetria.

## 9. Testes

- Compilador: `node --test` com fixture contendo regras de rede, exceções,
  cosmético e domínios.
- Matchers: testes C# (xUnit) e Kotlin (JUnit) usando os mesmos casos-golden em
  `shared-tests/`.
- PC: build Release, inicialização, 3 abas, navegação, escudo ligado/desligado,
  HTTPS-only, downloads, histórico, favoritos, modo privado e hibernação;
  screenshots para verificação visual.
- Android: `assembleRelease`, assinatura e `aapt dump badging`; testes JVM do
  matcher. Sem emulador/aparelho disponível nesta máquina: instalação e
  interação não podem ser verificadas em execução e isso será informado.
- Página de teste local com requisições a domínios de anúncio conhecidos e
  elementos cosméticos para validar bloqueio e contadores.

## 10. Empacotamento e entrega

- PC: `dotnet publish -c Release -r win-x64 --self-contained true
  -p:PublishSingleFile=true` gerando `VelarBrowser.exe` + zip.
- Android: `assembleRelease` assinado com o keystore existente em
  `2026-11-05/518914d1/tools`; entregar `VelarBrowser.apk`.
- Licenças: `THIRD_PARTY_NOTICES.md` com EasyList/EasyPrivacy (GPL-3.0),
  links e fontes; pacote de filtros derivado mantido sob GPL-3.0.
- Nome do pacote Android: `com.velarlabs.velarbrowser`.

## 11. Fases

1. Compilador de filtros + testes + casos-golden.
2. App Windows completo + empacotamento + smoke test.
3. App Android completo + APK assinado + testes JVM.
4. Verificação final, licenças, screenshots e entrega.

## 12. Decisões resolvidas

- Plataformas: PC + Android.
- Motor PC: .NET 10 + WebView2 (sem Electron).
- Nome: Velar Browser.
- Tema: segue o sistema, com override.
- Busca padrão: Google (DDG/Bing configuráveis).
- Escopo: núcleo leve; extras do Brave fora da v1.
