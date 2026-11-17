# Avisos de terceiros

O Velar Browser usa os componentes e dados abaixo. Este arquivo não altera as
licenças originais.

## Listas de filtros

- **EasyList** — https://easylist.to/easylist/easylist.txt — GPL-3.0.
- **EasyPrivacy** — https://easylist.to/easylist/easyprivacy.txt — GPL-3.0.

O pacote compilado em `filters/out/pack` (`hosts.txt`, `exceptions.txt`,
`patterns.tsv`, `cosmetic_generic.txt`, `cosmetic_domains.tsv`, `meta.json`) é
uma obra derivada dessas listas e é distribuído sob **GPL-3.0** dentro dos
artefatos do app. As listas originais são baixadas em tempo de build por
`filters/src/compile.mjs`; `filters/cache` guarda as cópias e os SHA-256
registrados em `meta.json`. O pacote gerado não é versionado no repositório.

O texto das licenças está disponível em https://www.gnu.org/licenses/gpl-3.0.html
e nos repositórios oficiais das listas.

## Windows

- **Microsoft.Web.WebView2** 1.0.2651.64 — SDK e runtime WebView2 da Microsoft,
  licenciados nos termos da Microsoft disponíveis no pacote NuGet e em
  https://developer.microsoft.com/microsoft-edge/webview2/.
- **.NET 10** — runtime e bibliotecas sob licença MIT
  (https://github.com/dotnet/runtime/blob/main/LICENSE.TXT).
- **Ícones** — glifos da Segoe MDL2 Assets, fornecidos com o Windows.

## Android

- **AndroidX AppCompat** 1.7.0 — Apache License 2.0.
- **AndroidX WebKit** 1.12.1 — Apache License 2.0.
- **Android Gradle Plugin**, **Gradle** e **Kotlin** — Apache License 2.0.
- **Ícones de interface** — derivados do Material Design Icons, Apache
  License 2.0 (https://github.com/google/material-design-icons).
- **Android WebView** — componente do sistema operacional, sob os termos do
  fabricante/dispositivo.

## Build

- **Gradle Wrapper** 8.11.1 — Apache License 2.0.
- **gradle-wrapper.jar** — distribuído pelo projeto Gradle, Apache License 2.0.
- **Node.js** é usado apenas em tempo de build para compilar as listas; não é
  empacotado com o navegador.

## Código do projeto

O código do Velar Browser é fornecido como está neste repositório. Nenhuma
licença adicional de terceiros se aplica a ele.
