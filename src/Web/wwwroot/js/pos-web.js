// Browser-only services for the web host: storage, network state, theme attribute and printing.
// The hidden-iframe printing itself is shared with the desktop host (_content/UI/js/print.js).
import { printInFrame, printHtml } from '../_content/UI/js/print.js';

export { printHtml };

export function storageGet(key) {
  try { return localStorage.getItem(key); } catch { return null; }
}

export function storageSet(key, value) {
  try {
    if (value === null || value === undefined) localStorage.removeItem(key);
    else localStorage.setItem(key, value);
  } catch { /* private mode or storage blocked */ }
}

export function setTheme(theme) {
  if (theme === 'light' || theme === 'dark') document.documentElement.setAttribute('data-theme', theme);
  else document.documentElement.removeAttribute('data-theme');
}

let networkRef = null;
function notifyOnline() { if (networkRef) networkRef.invokeMethodAsync('OnNetworkChanged', true); }
function notifyOffline() { if (networkRef) networkRef.invokeMethodAsync('OnNetworkChanged', false); }

export function watchNetwork(dotNetRef) {
  if (!networkRef) {
    window.addEventListener('online', notifyOnline);
    window.addEventListener('offline', notifyOffline);
  }
  networkRef = dotNetRef;
  return navigator.onLine;
}

// Prints a receipt document (the shared ReceiptLayout line model) through a hidden iframe and window.print().
// Text is set with textContent only, never as HTML.
export function printDocument(doc) {
  const width = doc.widthMm === 80 ? 80 : 58;
  return printInFrame((d) => {
    d.open();
    d.write('<!doctype html><html><head><meta charset="utf-8"><title>Receipt</title></head><body></body></html>');
    d.close();

    const style = d.createElement('style');
    style.textContent =
      `@page { size: ${width}mm auto; margin: 0; }` +
      `html, body { margin: 0; padding: 0; background: #fff; color: #000; }` +
      `body { width: ${width}mm; padding: 2mm 3mm; box-sizing: border-box; font: ${width === 80 ? 9.5 : 8}pt/1.35 'IBM Plex Mono', ui-monospace, monospace; }` +
      `.t { white-space: pre-wrap; word-break: break-word; } .c { text-align: center; } .r { text-align: right; } .b { font-weight: 700; }` +
      `.tall { font-size: 1.2em; } .dbl { font-size: 1.45em; margin: 1mm 0; }` +
      `.p { display: flex; justify-content: space-between; gap: 2mm; } .p > span:last-child { white-space: nowrap; }` +
      `.rule { border-top: 1px dashed #000; margin: 1.5mm 0; } .blank { height: 1em; }` +
      `.box { border: 1px solid #000; text-align: center; font-weight: 700; letter-spacing: .2em; margin-bottom: 1.5mm; }` +
      `.bars { display: flex; justify-content: center; height: 10mm; margin-top: 1mm; } .bars > span { display: block; height: 100%; }`;
    d.head.appendChild(style);

    const body = d.body;
    for (const line of doc.lines) {
      const el = d.createElement('div');
      const size = line.size === 'Double' ? ' dbl' : line.size === 'Tall' ? ' tall' : '';
      const bold = line.bold ? ' b' : '';
      switch (line.kind) {
        case 'Separator': el.className = 'rule'; break;
        case 'Blank': el.className = 'blank'; break;
        case 'Boxed': el.className = 'box'; el.textContent = line.left; break;
        case 'Barcode': {
          const bars = d.createElement('div');
          bars.className = 'bars';
          for (const [w, isBar] of line.bars || []) {
            const s = d.createElement('span');
            s.style.width = (w * (width === 80 ? 0.33 : 0.25)) + 'mm';
            s.style.background = isBar ? '#000' : '#fff';
            bars.appendChild(s);
          }
          el.appendChild(bars);
          const text = d.createElement('div');
          text.className = 'c';
          text.textContent = line.left;
          el.appendChild(text);
          break;
        }
        case 'Pair': {
          el.className = 'p' + size + bold;
          const l = d.createElement('span'); l.textContent = line.left;
          const r = d.createElement('span'); r.textContent = line.right || '';
          el.append(l, r);
          break;
        }
        default: {
          const align = line.align === 'Center' ? ' c' : line.align === 'Right' ? ' r' : '';
          el.className = 't' + align + size + bold;
          el.textContent = line.left;
        }
      }
      body.appendChild(el);
    }
  });
}

// Downloads bytes as a file (CSV exports, the import template). The name is set as the download attribute only;
// nothing is written into the page.
export function saveFile(name, contentType, bytes) {
  try {
    const blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = name || 'download';
    a.rel = 'noopener';
    a.style.display = 'none';
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 30000);
    return true;
  } catch {
    return false;
  }
}
