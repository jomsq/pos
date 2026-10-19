// Printing through a hidden iframe and window.print(). Shipped by the UI library but only imported by the host
// printer implementations (src/Web pos-web.js, src/Desktop WebViewDocumentPrinter), so src/UI never calls browser JS.
// Works in desktop browsers, WebView2 (Windows) and WKWebView.

const FONT_WAIT_MS = 1500;

// Creates a hidden iframe, lets fill(doc) write the document, waits for its fonts, then opens the print dialog.
// Resolves true once the dialog has closed (or shortly after print() returns), false if printing failed.
export function printInFrame(fill) {
  return new Promise((resolve) => {
    const frame = document.createElement('iframe');
    frame.setAttribute('aria-hidden', 'true');
    frame.setAttribute('tabindex', '-1');
    frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0;visibility:hidden';
    document.body.appendChild(frame);

    let done = false;
    const finish = (ok) => {
      if (done) return;
      done = true;
      setTimeout(() => frame.remove(), 500);
      resolve(ok);
    };

    let d;
    try {
      d = frame.contentDocument;
      fill(d);
    } catch {
      finish(false);
      return;
    }

    const win = frame.contentWindow;
    win.addEventListener('afterprint', () => finish(true));
    const go = () => setTimeout(() => {
      try { win.focus(); win.print(); } catch { finish(false); return; }
      // print() blocks until the dialog closes in most engines; afterprint does not fire everywhere.
      setTimeout(() => finish(true), 1000);
    }, 50);
    waitForFonts(d).then(go, go);
  });
}

function waitForFonts(d) {
  if (!d || !d.fonts || !d.fonts.ready) return Promise.resolve();
  if (d.body) void d.body.offsetHeight; // lay out once so the @font-face fonts start loading
  return Promise.race([d.fonts.ready, new Promise((r) => setTimeout(r, FONT_WAIT_MS))]);
}

// Prints a complete HTML document built by src/UI (DocumentLayout): every text value in it is HTML-encoded and it
// contains no scripts. pageSize ("38mm 25mm", "A4", …) is only used when the document has no @page rule of its own.
export function printHtml(html, pageSize) {
  return printInFrame((d) => {
    d.open();
    d.write(html);
    d.close();
    if (pageSize && !String(html).includes('@page')) {
      const style = d.createElement('style');
      style.textContent = `@page { size: ${pageSize}; margin: 0; }`;
      d.head.appendChild(style);
    }
  });
}
