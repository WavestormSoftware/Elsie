namespace Elsie.DocsGen;

/// <summary>Static CSS and inline JavaScript used by the generated documentation site.</summary>
public static class SiteAssets
{
    public const string Css = """
:root {
  color-scheme: light;
  --bg: #fbfaf7;
  --surface: #ffffff;
  --surface-2: #f3f5f8;
  --text: #1b1f24;
  --muted: #57606a;
  --border: #d7dde5;
  --border-strong: #b9c2ce;
  --accent: #0b5cad;
  --accent-strong: #084b8f;
  --accent-soft: #e8f1fb;
  --code-bg: #f2f4f7;
  --code-border: #dde2e9;
  --inline-code-bg: #eef1f5;
  --danger: #b42318;
  --shadow: 0 1px 2px rgba(15, 23, 42, .06), 0 8px 24px rgba(15, 23, 42, .04);
  --sidebar-width: 288px;
  --content-width: 920px;
  --font-sans: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "Helvetica Neue", Arial, "Noto Sans", sans-serif;
  --font-mono: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, "Liberation Mono", "Courier New", monospace;
}

@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) {
    color-scheme: dark;
    --bg: #0e1319;
    --surface: #141b23;
    --surface-2: #1a232e;
    --text: #e6edf3;
    --muted: #9fabb8;
    --border: #2a3644;
    --border-strong: #3b4a5c;
    --accent: #7cb7ff;
    --accent-strong: #a6ceff;
    --accent-soft: #17304d;
    --code-bg: #111923;
    --code-border: #293545;
    --inline-code-bg: #1e2935;
    --danger: #ff9b90;
    --shadow: 0 1px 2px rgba(0, 0, 0, .3), 0 8px 24px rgba(0, 0, 0, .2);
  }
}

:root[data-theme="dark"] {
  color-scheme: dark;
  --bg: #0e1319;
  --surface: #141b23;
  --surface-2: #1a232e;
  --text: #e6edf3;
  --muted: #9fabb8;
  --border: #2a3644;
  --border-strong: #3b4a5c;
  --accent: #7cb7ff;
  --accent-strong: #a6ceff;
  --accent-soft: #17304d;
  --code-bg: #111923;
  --code-border: #293545;
  --inline-code-bg: #1e2935;
  --danger: #ff9b90;
  --shadow: 0 1px 2px rgba(0, 0, 0, .3), 0 8px 24px rgba(0, 0, 0, .2);
}

*, *::before, *::after { box-sizing: border-box; }

html {
  -webkit-text-size-adjust: 100%;
  scroll-behavior: smooth;
  scroll-padding-top: 5.5rem;
}

body {
  margin: 0;
  background: var(--bg);
  color: var(--text);
  font-family: var(--font-sans);
  font-size: 16px;
  line-height: 1.65;
  min-width: 0;
}

a { color: var(--accent); text-decoration-thickness: .08em; text-underline-offset: .18em; }
a:hover { color: var(--accent-strong); }
a:focus-visible, button:focus-visible, input:focus-visible {
  outline: 3px solid var(--accent);
  outline-offset: 2px;
  border-radius: 4px;
}

img, svg { max-width: 100%; height: auto; }

code, pre, kbd, samp { font-family: var(--font-mono); font-size: .9em; }

code {
  background: var(--inline-code-bg);
  border-radius: 4px;
  padding: .12em .35em;
  overflow-wrap: anywhere;
}

pre {
  margin: 0;
  padding: 1rem 1.1rem;
  overflow-x: auto;
  -webkit-overflow-scrolling: touch;
  background: var(--code-bg);
  color: var(--text);
  line-height: 1.55;
  tab-size: 2;
}

pre code {
  background: transparent;
  padding: 0;
  border-radius: 0;
  font-size: .875rem;
  overflow-wrap: normal;
  white-space: pre;
}

.skip-link {
  position: absolute;
  left: .75rem;
  top: -3rem;
  z-index: 100;
  background: var(--surface);
  color: var(--accent);
  border: 1px solid var(--accent);
  border-radius: 6px;
  padding: .5rem .75rem;
  font-weight: 600;
}
.skip-link:focus { top: .75rem; }

.topbar {
  position: sticky;
  top: 0;
  z-index: 40;
  display: flex;
  align-items: center;
  gap: .75rem;
  min-height: 58px;
  padding: .55rem 1.25rem;
  background: color-mix(in srgb, var(--surface) 92%, transparent);
  border-bottom: 1px solid var(--border);
  backdrop-filter: blur(10px);
}

.brand {
  display: inline-flex;
  align-items: baseline;
  gap: .45rem;
  color: var(--text);
  text-decoration: none;
  font-weight: 800;
  font-size: 1.18rem;
  letter-spacing: -.02em;
}
.brand .brand-mark {
  display: inline-grid;
  place-items: center;
  width: 1.65rem;
  height: 1.65rem;
  border-radius: 7px;
  background: var(--accent);
  color: #ffffff;
  font-size: .95rem;
  line-height: 1;
}
.brand:hover { color: var(--accent); }
.topbar-tagline { color: var(--muted); font-size: .85rem; margin-left: .15rem; }

.topbar-links {
  display: flex;
  align-items: center;
  gap: .2rem;
  margin-left: auto;
}
.topbar-links a {
  color: var(--text);
  text-decoration: none;
  font-weight: 600;
  font-size: .9rem;
  padding: .35rem .6rem;
  border-radius: 6px;
}
.topbar-links a:hover { background: var(--surface-2); color: var(--accent); }
.topbar-links a[aria-current="page"] { background: var(--accent-soft); color: var(--accent-strong); }
.topbar-actions { display: flex; align-items: center; gap: .4rem; }

.theme-toggle, .menu-toggle {
  appearance: none;
  border: 1px solid var(--border);
  background: var(--surface);
  color: var(--text);
  font: inherit;
  font-size: .85rem;
  font-weight: 600;
  border-radius: 7px;
  padding: .38rem .62rem;
  cursor: pointer;
  line-height: 1.3;
}
.theme-toggle:hover, .menu-toggle:hover { border-color: var(--accent); color: var(--accent); }
.menu-toggle { display: none; margin-left: auto; }

.layout {
  display: grid;
  grid-template-columns: var(--sidebar-width) minmax(0, 1fr);
  max-width: 1420px;
  margin: 0 auto;
  min-width: 0;
}
.layout.no-sidebar { grid-template-columns: minmax(0, 1fr); }
.layout.no-sidebar .content { max-width: 1040px; margin: 0 auto; }

.sidebar {
  position: sticky;
  top: 58px;
  height: calc(100vh - 58px);
  overflow-y: auto;
  overscroll-behavior: contain;
  padding: 1.1rem .85rem 2rem 1rem;
  border-right: 1px solid var(--border);
  background: var(--surface);
  scrollbar-width: thin;
}

.site-nav { font-size: .88rem; }
.nav-section { margin-bottom: 1.4rem; }
.nav-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin: 0 .4rem .45rem;
  color: var(--muted);
  font-size: .72rem;
  font-weight: 800;
  letter-spacing: .09em;
  text-transform: uppercase;
}
.nav-heading a { color: inherit; text-decoration: none; }
.nav-heading a:hover { color: var(--accent); }
.site-nav ul { list-style: none; margin: 0; padding: 0; }
.site-nav li { margin: 0; }
.site-nav a {
  display: block;
  padding: .32rem .55rem;
  border-left: 3px solid transparent;
  border-radius: 0 5px 5px 0;
  color: var(--text);
  text-decoration: none;
  line-height: 1.4;
  overflow-wrap: anywhere;
}
.site-nav a:hover { background: var(--surface-2); color: var(--accent-strong); }
.site-nav a.active, .site-nav a[aria-current="page"] {
  background: var(--accent-soft);
  border-left-color: var(--accent);
  color: var(--accent-strong);
  font-weight: 700;
}
.nav-types { margin: .15rem 0 .4rem .8rem !important; padding-left: .45rem !important; border-left: 1px solid var(--border); }
.nav-types a { font-size: .82rem; padding: .24rem .5rem; }
.nav-note { padding: .3rem .55rem; color: var(--muted); font-size: .78rem; }

.content {
  min-width: 0;
  padding: 2rem clamp(1rem, 3.5vw, 3.25rem) 4rem;
  overflow-wrap: break-word;
}
.content > * { max-width: var(--content-width); }
.layout.no-sidebar .content > * { max-width: none; }

.page-head { margin-bottom: 1.6rem; }
h1, h2, h3, h4, h5, h6 {
  line-height: 1.25;
  letter-spacing: -.015em;
  margin: 0 0 .6rem;
  font-weight: 750;
}
h1 { font-size: clamp(1.85rem, 4vw, 2.55rem); }
h2 { font-size: clamp(1.35rem, 2.6vw, 1.7rem); margin-top: 2.3rem; padding-bottom: .35rem; border-bottom: 1px solid var(--border); }
h3 { font-size: 1.18rem; margin-top: 1.9rem; }
h4 { font-size: 1.02rem; margin-top: 1.3rem; color: var(--muted); }
p { margin: .85rem 0; }
.lede { color: var(--muted); font-size: 1.08rem; max-width: 70ch; }
.eyebrow { margin: 0 0 .25rem; color: var(--muted); font-size: .78rem; text-transform: uppercase; letter-spacing: .08em; font-weight: 800; }
.muted { color: var(--muted); }

.heading-link {
  margin-left: .4rem;
  color: var(--muted);
  opacity: 0;
  text-decoration: none;
  font-size: .8em;
  transition: opacity .12s ease;
}
h1:hover .heading-link, h2:hover .heading-link, h3:hover .heading-link, h4:hover .heading-link, .heading-link:focus-visible { opacity: 1; }

.content > ul, .content > ol { padding-left: 1.4rem; }
li { margin: .25rem 0; }
li > ul, li > ol { margin-top: .25rem; }
.task-box { color: var(--accent); font-size: 1.05em; }

blockquote {
  margin: 1.1rem 0;
  padding: .7rem 1rem;
  border-left: 4px solid var(--accent);
  background: var(--surface-2);
  border-radius: 0 7px 7px 0;
  color: var(--text);
}
blockquote > :first-child { margin-top: 0; }
blockquote > :last-child { margin-bottom: 0; }

hr { border: 0; border-top: 1px solid var(--border); margin: 2rem 0; }

.table-wrap {
  width: 100%;
  max-width: 100%;
  overflow-x: auto;
  margin: 1.1rem 0;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}
table { border-collapse: collapse; width: 100%; min-width: 32rem; font-size: .9rem; }
th, td { padding: .6rem .75rem; text-align: left; vertical-align: top; border-bottom: 1px solid var(--border); overflow-wrap: anywhere; }
th { background: var(--surface-2); font-weight: 700; }
tr:last-child td { border-bottom: 0; }
table code { white-space: normal; }

.code-block {
  margin: 1.1rem 0;
  border: 1px solid var(--code-border);
  border-radius: 9px;
  background: var(--code-bg);
  box-shadow: var(--shadow);
  overflow: hidden;
  max-width: 100%;
}
.code-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: .75rem;
  padding: .4rem .65rem .4rem .9rem;
  border-bottom: 1px solid var(--code-border);
  background: var(--surface-2);
  font-family: var(--font-mono);
  font-size: .74rem;
  color: var(--muted);
}
.code-lang { text-transform: lowercase; letter-spacing: .02em; }
.code-copy {
  appearance: none;
  border: 1px solid var(--border);
  border-radius: 5px;
  background: var(--surface);
  color: var(--muted);
  font-family: var(--font-sans);
  font-size: .74rem;
  font-weight: 600;
  line-height: 1.2;
  padding: .25rem .5rem;
  cursor: pointer;
}
.code-copy:hover { color: var(--accent); border-color: var(--accent); }
.code-block pre { border: 0; border-radius: 0; }

.content .code-block code, .content .api-declaration code, .content .api-signature code { font-size: .86rem; }
.api-declaration, .api-signature {
  margin: 1rem 0;
  border: 1px solid var(--code-border);
  border-radius: 8px;
  background: var(--code-bg);
  overflow-x: auto;
  padding: .9rem 1rem;
}
.api-declaration pre, .api-signature pre { padding: 0; background: transparent; }
.api-signature { margin: 0 0 .85rem; padding: .7rem .85rem; }
.api-signature code { white-space: pre-wrap; overflow-wrap: anywhere; }
.api-declaration code { white-space: pre-wrap; overflow-wrap: anywhere; }
.api-signature .kw, .api-declaration .kw { color: var(--accent-strong); font-weight: 700; }
.type-link { text-decoration: none; }
.type-link:hover code { text-decoration: underline; }
.type-link.external::after { content: "↗"; font-size: .7em; margin-left: .1em; opacity: .7; }
code.type-name, code.xref { background: transparent; padding: 0; }
.type-param { color: var(--accent-strong); }

.breadcrumb { display: flex; flex-wrap: wrap; gap: .4rem; align-items: center; color: var(--muted); font-size: .85rem; margin-bottom: 1rem; }
.breadcrumb a { color: var(--muted); text-decoration: none; }
.breadcrumb a:hover { color: var(--accent); text-decoration: underline; }
.api-namespace { color: var(--muted); margin-top: -.2rem; }

.api-section { margin-top: 2.4rem; }
.api-member {
  margin: 1.5rem 0;
  padding: 0 0 1.1rem;
  border-bottom: 1px solid var(--border);
  scroll-margin-top: 5.5rem;
}
.api-member:last-child { border-bottom: 0; }
.api-member h3 { margin: 0 0 .45rem; font-size: 1.08rem; }
.member-anchor { color: var(--text); text-decoration: none; }
.member-anchor:hover { color: var(--accent); }
.doc-summary p:first-child { margin-top: .2rem; }
.doc-body h4 { margin: 1rem 0 .3rem; font-size: .8rem; text-transform: uppercase; letter-spacing: .06em; }
.doc-remarks, .api-parameters, .api-returns, .api-exceptions, .see-also { margin-top: .9rem; }
dl.params { margin: .35rem 0; display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: .35rem .9rem; }
dl.params dt { font-weight: 600; }
dl.params dd { margin: 0; color: var(--text); min-width: 0; }
.param-type { color: var(--muted); font-size: .86em; margin-left: .25rem; }
dl.related-list { display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: .4rem 1rem; margin: 0; }
dl.related-list dt { color: var(--muted); font-weight: 600; }
dl.related-list dd { margin: 0; min-width: 0; }

.type-list { list-style: none; padding: 0; margin: 1rem 0; }
.type-list li { padding: .65rem 0; border-bottom: 1px solid var(--border); margin: 0; }
.type-list li:last-child { border-bottom: 0; }
.type-list-head { display: flex; flex-wrap: wrap; align-items: baseline; gap: .5rem; }
.type-list-head a { font-weight: 700; text-decoration: none; }
.type-list-head a:hover code { text-decoration: underline; }
.type-list p { margin: .25rem 0 0; color: var(--muted); font-size: .9rem; }
.kind-badge {
  display: inline-block;
  font-size: .68rem;
  font-weight: 700;
  letter-spacing: .03em;
  text-transform: uppercase;
  color: var(--muted);
  background: var(--surface-2);
  border: 1px solid var(--border);
  border-radius: 99px;
  padding: .08rem .45rem;
}
.type-index-group h2 { display: flex; align-items: center; gap: .55rem; }
.type-index-group h2 .count { font-size: .75rem; color: var(--muted); font-weight: 600; border: 1px solid var(--border); border-radius: 99px; padding: .05rem .45rem; }
.type-index-group h2 a { color: var(--text); text-decoration: none; }
.type-index-group h2 a:hover { color: var(--accent); }
.search-hidden { display: none !important; }

.search-widget { margin: 1.1rem 0 1.6rem; padding: 1rem; border: 1px solid var(--border); border-radius: 10px; background: var(--surface); box-shadow: var(--shadow); }
.search-widget label { display: block; font-weight: 700; font-size: .88rem; margin-bottom: .4rem; }
.search-input {
  width: 100%;
  min-width: 0;
  font: inherit;
  color: var(--text);
  background: var(--bg);
  border: 1px solid var(--border-strong);
  border-radius: 7px;
  padding: .6rem .75rem;
}
.search-input:focus { border-color: var(--accent); outline: 3px solid color-mix(in srgb, var(--accent) 25%, transparent); outline-offset: 1px; }
.search-meta { margin: .45rem 0 0; color: var(--muted); font-size: .8rem; }
.search-results { list-style: none; margin: .8rem 0 0; padding: 0; }
.search-results li { margin: 0; padding: .55rem 0; border-top: 1px solid var(--border); }
.search-results a { font-weight: 700; text-decoration: none; }
.search-results p { margin: .15rem 0 0; color: var(--muted); font-size: .86rem; }
.search-results .result-meta { color: var(--muted); font-size: .76rem; margin-left: .4rem; font-weight: 400; }

.hero { padding: clamp(2.2rem, 6vw, 4.2rem) 0 1.6rem; }
.hero h1 { font-size: clamp(2.6rem, 7vw, 4.4rem); letter-spacing: -.04em; margin-bottom: .6rem; }
.hero .tagline { font-size: clamp(1.1rem, 2.6vw, 1.35rem); color: var(--muted); max-width: 62ch; margin: 0 0 1.2rem; }
.hero-actions { display: flex; flex-wrap: wrap; gap: .65rem; margin: 1.3rem 0; }
.button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: .35rem;
  min-height: 2.55rem;
  padding: .55rem 1rem;
  border-radius: 8px;
  border: 1px solid var(--accent);
  background: var(--accent);
  color: #ffffff;
  font-weight: 700;
  text-decoration: none;
  line-height: 1.2;
}
.button:hover { background: var(--accent-strong); border-color: var(--accent-strong); color: #ffffff; }
.button.secondary { background: var(--surface); color: var(--accent-strong); border-color: var(--border-strong); }
.button.secondary:hover { border-color: var(--accent); background: var(--surface-2); color: var(--accent-strong); }

.card-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(230px, 100%), 1fr)); gap: 1rem; margin: 1.6rem 0; }
.card {
  display: flex;
  flex-direction: column;
  gap: .35rem;
  padding: 1.1rem;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--surface);
  color: var(--text);
  text-decoration: none;
  box-shadow: var(--shadow);
  min-width: 0;
}
.card:hover { border-color: var(--accent); color: var(--text); transform: translateY(-1px); }
.card h2, .card h3 { margin: 0; font-size: 1.05rem; border: 0; padding: 0; }
.card p { margin: 0; color: var(--muted); font-size: .9rem; }
.card .card-kicker { color: var(--muted); font-size: .72rem; font-weight: 800; letter-spacing: .08em; text-transform: uppercase; }

.feature-list { padding-left: 1.3rem; max-width: 68ch; }
.feature-list li { margin: .45rem 0; }

.doc-footer { margin-top: 3rem; padding-top: 1rem; border-top: 1px solid var(--border); color: var(--muted); font-size: .85rem; display: flex; flex-wrap: wrap; gap: .75rem; justify-content: space-between; }
.doc-footer a { color: var(--muted); }
.doc-footer a:hover { color: var(--accent); }

.site-footer { border-top: 1px solid var(--border); padding: 1.2rem 1.25rem; color: var(--muted); font-size: .82rem; text-align: center; }
.site-footer a { color: var(--muted); }

@media (max-width: 900px) {
  .topbar { padding: .5rem .8rem; gap: .5rem; }
  .topbar-tagline { display: none; }
  .topbar-links { display: none; }
  .topbar-actions { margin-left: auto; }
  .menu-toggle { display: inline-flex; margin-left: 0; }
  .layout { display: block; }
  .sidebar {
    position: fixed;
    top: 58px;
    left: 0;
    bottom: 0;
    width: min(84vw, 320px);
    height: auto;
    z-index: 35;
    transform: translateX(-105%);
    transition: transform .18s ease;
    box-shadow: 8px 0 28px rgba(0, 0, 0, .18);
    border-right: 1px solid var(--border);
  }
  body.nav-open .sidebar { transform: translateX(0); }
  body.nav-open::after { content: ""; position: fixed; inset: 58px 0 0; background: rgba(10, 15, 22, .45); z-index: 30; }
  .content { padding: 1.35rem 1rem 3rem; }
  h2 { margin-top: 1.8rem; }
  .api-member { scroll-margin-top: 4.5rem; }
  dl.params, dl.related-list { grid-template-columns: minmax(0, 1fr); gap: .1rem; }
  dl.params dd, dl.related-list dd { margin-bottom: .5rem; }
  table { min-width: 28rem; }
}

@media (max-width: 520px) {
  body { font-size: 15.5px; }
  .topbar { min-height: 54px; }
  .sidebar { top: 54px; }
  body.nav-open::after { inset: 54px 0 0; }
  .theme-toggle { padding: .35rem .48rem; }
  .hero { padding-top: 1.6rem; }
  .hero-actions .button { width: 100%; }
  .card-grid { grid-template-columns: minmax(0, 1fr); }
  pre { padding: .8rem .75rem; }
  .code-head { padding: .35rem .5rem .35rem .7rem; }
}

@media print {
  .topbar, .sidebar, .code-copy, .search-widget { display: none !important; }
  .layout { display: block; }
  .content { padding: 0; }
  a { color: inherit; text-decoration: underline; }
}
""";

    public const string InlineScript = """
(function () {
  var root = document.documentElement;
  function currentTheme() {
    var explicit = root.getAttribute('data-theme');
    if (explicit === 'dark' || explicit === 'light') return explicit;
    return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  }
  function syncThemeButton() {
    var dark = currentTheme() === 'dark';
    document.querySelectorAll('.theme-toggle').forEach(function (button) {
      button.textContent = dark ? 'Light' : 'Dark';
      button.setAttribute('aria-label', dark ? 'Switch to light theme' : 'Switch to dark theme');
      button.setAttribute('aria-pressed', dark ? 'true' : 'false');
    });
  }
  syncThemeButton();

  document.addEventListener('click', function (event) {
    var themeButton = event.target.closest('.theme-toggle');
    if (themeButton) {
      var next = currentTheme() === 'dark' ? 'light' : 'dark';
      root.setAttribute('data-theme', next);
      try { localStorage.setItem('elsie-theme', next); } catch (e) {}
      syncThemeButton();
      return;
    }

    var menuButton = event.target.closest('.menu-toggle');
    if (menuButton) {
      var open = document.body.classList.toggle('nav-open');
      menuButton.setAttribute('aria-expanded', open ? 'true' : 'false');
      return;
    }

    var copyButton = event.target.closest('.code-copy');
    if (copyButton) {
      var block = copyButton.closest('.code-block');
      var code = block ? block.querySelector('pre code') : null;
      if (!code) return;
      var text = code.textContent || '';
      function done(ok) {
        copyButton.textContent = ok ? 'Copied' : 'Copy failed';
        window.setTimeout(function () { copyButton.textContent = 'Copy'; }, 1500);
      }
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(function () { done(true); }, function () { done(false); });
      } else {
        var area = document.createElement('textarea');
        area.value = text;
        area.setAttribute('readonly', '');
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();
        var ok = false;
        try { ok = document.execCommand('copy'); } catch (e) {}
        document.body.removeChild(area);
        done(ok);
      }
      return;
    }

    if (event.target.closest('.sidebar a')) {
      document.body.classList.remove('nav-open');
      var menu = document.querySelector('.menu-toggle');
      if (menu) menu.setAttribute('aria-expanded', 'false');
    }
  });

  document.addEventListener('keydown', function (event) {
    if (event.key === 'Escape' && document.body.classList.contains('nav-open')) {
      document.body.classList.remove('nav-open');
      var menu = document.querySelector('.menu-toggle');
      if (menu) {
        menu.setAttribute('aria-expanded', 'false');
        menu.focus();
      }
    }
  });

  var widget = document.querySelector('[data-type-search]');
  if (widget) {
    var input = widget.querySelector('input');
    var meta = widget.querySelector('.search-meta');
    var results = widget.querySelector('.search-results');
    var mode = widget.getAttribute('data-mode') || 'dynamic';
    var rootPrefix = widget.getAttribute('data-root') || '';
    var dataNode = document.getElementById('search-data');
    var entries = [];
    if (dataNode) {
      try { entries = JSON.parse(dataNode.textContent || '[]'); } catch (e) { entries = []; }
    }

    function renderDynamic(query) {
      if (!results) return;
      results.textContent = '';
      var needle = query.trim().toLowerCase();
      if (!needle) {
        if (meta) meta.textContent = entries.length + ' types indexed. Search by name, namespace, or keyword.';
        return;
      }
      var tokens = needle.split(/\s+/).filter(Boolean);
      var matches = entries.filter(function (entry) {
        var haystack = [entry.name, entry.fullName, entry.namespace, entry.kind, entry.summary || ''].join(' ').toLowerCase();
        return tokens.every(function (token) { return haystack.indexOf(token) >= 0; });
      });
      if (meta) meta.textContent = matches.length + (matches.length === 1 ? ' type' : ' types') + ' match “' + query.trim() + '”';
      var limit = matches.slice(0, 80);
      limit.forEach(function (entry) {
        var item = document.createElement('li');
        var link = document.createElement('a');
        link.href = rootPrefix + entry.url;
        link.textContent = entry.name;
        var metaSpan = document.createElement('span');
        metaSpan.className = 'result-meta';
        metaSpan.textContent = entry.namespace + ' · ' + entry.kind;
        link.appendChild(metaSpan);
        item.appendChild(link);
        if (entry.summary) {
          var p = document.createElement('p');
          p.textContent = entry.summary;
          item.appendChild(p);
        }
        results.appendChild(item);
      });
      if (matches.length === 0) {
        var empty = document.createElement('li');
        empty.textContent = 'No types match “' + query.trim() + '”.';
        results.appendChild(empty);
      }
    }

    function filterStatic(query) {
      var index = document.getElementById('type-index');
      if (!index) {
        renderDynamic(query);
        return;
      }
      var needle = query.trim().toLowerCase();
      var tokens = needle.split(/\s+/).filter(Boolean);
      var visible = 0;
      var items = index.querySelectorAll('[data-type-search-item]');
      items.forEach(function (item) {
        var haystack = (item.getAttribute('data-name') + ' ' + item.getAttribute('data-fullname') + ' ' + item.getAttribute('data-namespace') + ' ' + (item.textContent || '')).toLowerCase();
        var match = tokens.every(function (token) { return haystack.indexOf(token) >= 0; });
        item.classList.toggle('search-hidden', !match);
        if (match) visible++;
      });
      index.querySelectorAll('.type-index-group').forEach(function (group) {
        var hasVisible = group.querySelector('[data-type-search-item]:not(.search-hidden)');
        group.classList.toggle('search-hidden', !hasVisible);
      });
      if (meta) {
        meta.textContent = needle ? visible + (visible === 1 ? ' type' : ' types') + ' match “' + query.trim() + '”' : entries.length + ' types indexed.';
      }
    }

    if (input) {
      input.addEventListener('input', function () {
        if (mode === 'filter') filterStatic(input.value);
        else renderDynamic(input.value);
      });
      if (mode === 'dynamic') renderDynamic(input.value);
      else if (mode === 'filter') filterStatic(input.value);
    }
  }
})();
""";
}
