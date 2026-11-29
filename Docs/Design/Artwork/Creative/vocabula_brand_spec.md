# vocabula Brand & Visual Asset Specification

## 1. Identity & Wordmark Rules

- **Name & Casing:** Always written **`vocabula`** in all lowercase wherever user-facing (wordmark, website headers, READMEs, release notes, and UI), even at the start of a sentence. PascalCase (`Vocabula.exe`, `%AppData%\Vocabula`) is reserved strictly for internal file, folder, and assembly paths.
- **Primary Mark (\*The Neural Lexicon\*):** Faceted teal hexagon cut into an open **V** cradling an inverted warm copper triangle, with channels separating the top cap from the lower shell and core.
- **Render Variants:**
  - **Flat Vector (`vocabula-icon.svg` / `-small.svg` / `-mono-\*.svg`):** Used for all application UI chrome, `.ico` packages (16–256 px), installers, title bars, and any marketing placement under **64 px**.
  - **Dimensional Glass Render:** Used for hero banners, social cards, splash screens, and marketing headers at **128 px and above** where refraction, depth, and ambient copper glow remain crisp.
- **Clearance & Orientation:** Maintain a minimum clear space equal to **15% of the mark's width** on all sides. The mark never mirrors in right-to-left (Arabic/Hebrew) layouts.   

## 2. Color Palette

| **Role**              | **Token / Context**          | **Hex**               | **Usage Notes**                                              |
| --------------------- | ---------------------------- | --------------------- | ------------------------------------------------------------ |
| **Brand Primary**     | Deep Teal (Mark & Light UI)  | `#0E6E6E`             | Flat mark outer hexagon, primary buttons, active selections  |
| **Brand Light Tint**  | Bright Teal (Dark UI & Glow) | `#4FB3AE`             | Dark-mode UI primary, glass edge highlights, node network lines |
| **Accent Primary**    | Warm Copper (Mark Core)      | `#D97736`             | Flat mark inner triangle, dimensional glass core glow        |
| **Accent UI**         | Accessible Copper            | `#D27334`             | Keyboard focus frames and selected tab indicator (meets 3:1 contrast) |
| **Accent Light Tint** | Soft Copper (Dark UI)        | `#E8925A`             | Dark-mode accent highlights and secondary indicators         |
| **Dark Surface**      | Deep Teal-Charcoal           | `#0D1B1E` – `#151D24` | Dark hero banners, README headers, social cards, mono-dark mark |
| **Light Surface**     | Cool Mist / Off-White        | `#F4F8F8` – `#FFFFFF` | Light landing-page headers, documentation cards, light social tiles |

## 3. Typography & Messaging Hierarchy

- **UI & Documentation Typeface:** **Segoe UI Variable** (Display for headings, Text for body), falling back to **Segoe UI** on Windows 10.
- **Marketing Wordmark & Taglines:** Clean geometric/humanist sans-serif in bold lowercase (`vocabula`) paired with regular-weight sentence-case subtitles (no trailing period).
- **Approved Positioning Lines (by Context):**
  - **General / Hero:** *intelligent terminology extraction & management*
  - **Workflow / Pipeline:** *from raw texts to multilingual termbases*
  - **Standalone Desktop / Compatibility:** *standalone terminology management for Windows — native `.ttb` and `.sdltb` without Studio or MultiTerm*
  - **AI & Automation:** *statistical & AI term extraction with built-in assistant and MCP server*   

## 4. Marketing & Release Asset Matrix

| **Asset**                         | **Aspect / Target Size**  | **Theme**    | **Status** | **Target Location / Use**                                    |
| --------------------------------- | ------------------------- | ------------ | ---------- | ------------------------------------------------------------ |
| **Master Vector Mark**            | `1:1` (`256×256` grid)    | Transparent  | Ready      | `Docs/Design/Artwork/vocabula-icon.svg`                      |
| **Small Vector Mark**             | `1:1` (`16–24 px`)        | Transparent  | Ready      | `Docs/Design/Artwork/vocabula-icon-small.svg`                |
| **Mono Vector Marks**             | `1:1` (White / `#151D24`) | Transparent  | Ready      | `vocabula-icon-mono-light.svg`, `-mono-dark.svg`             |
| **Dimensional Glass Icon**        | `1:1` (`1024×1024`)       | Transparent  | Ready      | Splash screens, marketing composites, release graphics       |
| **Header / README Banner (Dark)** | `21:9` (`1680×720`)       | Dark         | Ready      | GitHub `README.md`, dark landing-page hero, release headers  |
| **Header Banner (Light)**         | `21:9` (`1680×720`)       | Light        | Ready      | Light website hero sections, documentation portal headers    |
| **Social / Avatar Card (Dark)**   | `1:1` (`1080×1080`)       | Dark         | Ready      | Social posts, repository social avatars, announcement graphics |
| **Social / Avatar Card (Light)**  | `1:1` (`1080×1080`)       | Light        | Needed     | Light-theme social cards, blog thumbnails (`multifarious.filkin.com`) |
| **OpenGraph / Link Preview**      | `1.91:1` (`1200×630`)     | Dark & Light | Needed     | `og:image` / `twitter:card` metadata for website & GitHub social preview |
| **Text-Free Hero Backdrops**      | `21:9` / `16:9`           | Dark & Light | Needed     | Web headers where HTML headings, download buttons, or shields.io badges overlay the canvas |

## 5. Production & Release Hygiene

- **Theme Selection:** Use the **dark `21:9` banner** on GitHub `README.md` so it stays legible whether a visitor views GitHub in Light or Dark mode; use the **light `21:9` banner** on light-background documentation or product pages.   
- **Export Naming:** Keep lowercase slugs matching repository conventions (`vocabula-banner-dark.png`, `vocabula-banner-light.png`, `vocabula-social-dark.png`, `vocabula-social-light.png`, `vocabula-og.png`) under `Docs/Design/Artwork/`.

## 6. OpenGraph

**OpenGraph** (the Open Graph protocol, originally created by Facebook) is an open metadata standard that lets web pages control how they appear when shared as links across social media platforms, messaging apps, and collaboration tools (such as LinkedIn, X/Twitter, WhatsApp, Signal, Slack, Teams, Discord, and GitHub social previews).

Without OpenGraph tags, sharing a URL forces the platform to guess what title, description, and thumbnail image to display—often grabbing a random page icon or an awkwardly cropped screenshot. With OpenGraph tags in the HTML `<head>`, your page explicitly defines the preview card.

### Core OpenGraph Tags

| **Tag**              | **Purpose**                                                  | **Example**                                                  |
| -------------------- | ------------------------------------------------------------ | ------------------------------------------------------------ |
| **`og:title`**       | The headline shown on the link preview card.                 | `vocabula — intelligent terminology extraction & management` |
| **`og:description`** | A concise 1–2 sentence summary underneath the title.         | `Standalone Windows terminology management and extraction for .ttb and .sdltb termbases.` |
| **`og:image`**       | The absolute HTTPS URL to the preview banner image (ideally **1200×630 px**, matching the `1.91:1` aspect ratio). | `[https://multifarious.filkin.com/assets/vocabula-og.png](https://multifarious.filkin.com/assets/vocabula-og.png)` |
| **`og:url`**         | The canonical URL of the shared page.                        | `[https://multifarious.filkin.com/vocabula/](https://multifarious.filkin.com/vocabula/)` |
| **`og:type`**        | The type of content (`website`, `article`, `software`, etc.). | `website`                                                    |

### Minimal HTML Example

HTML

```
<head>
  <meta property="og:title" content="vocabula — intelligent terminology extraction & management" />
  <meta property="og:description" content="Standalone Windows terminology management and extraction for .ttb and .sdltb termbases." />
  <meta property="og:image" content="https://multifarious.filkin.com/assets/vocabula-og.png" />
  <meta property="og:url" content="https://multifarious.filkin.com/vocabula/" />
  <meta property="og:type" content="website" />
  <!-- Optional X/Twitter large-card fallback -->
  <meta name="twitter:card" content="summary_large_image" />
</head>
```

*(Note: For WordPress sites, SEO plugins like Yoast SEO or Rank Math—or a lightweight custom `wp_head` snippet—output these tags automatically per page or post, and GitHub also has a dedicated **Social preview** upload slot under repository **Settings** that uses the exact same `1200×630` image.)*
