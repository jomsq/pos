// Keyboard shortcuts for the counter screens. Shipped by the UI library but only imported by the host
// IHotkeyService implementations (src/Web, src/Desktop), so src/UI itself never calls browser JS.
let listener = null;
let target = null;
let chords = new Set();

const plainKeys = new Set(['Enter', 'Delete', 'Backspace']);

function chordOf(e) {
  let key = null;
  if (/^F([1-9]|1[0-2])$/.test(e.key)) key = e.key;
  else if (e.key === 'Escape' || plainKeys.has(e.key)) key = e.key;
  else if (e.code === 'NumpadEnter') key = 'Enter';
  else if (/^(Digit|Numpad)[0-9]$/.test(e.code)) key = e.code.slice(-1);
  else if (/^Key[A-Z]$/.test(e.code)) key = e.code.slice(3);
  if (!key) return null;

  const ctrl = e.ctrlKey || e.metaKey;
  if (key.length === 1 && e.shiftKey) return null;           // "!" and capitals are typing, not shortcuts
  if (/^[A-Z]$/.test(key) && !ctrl && !e.altKey) return null; // plain letters are typing

  const parts = [];
  if (ctrl) parts.push('Ctrl');
  if (e.altKey) parts.push('Alt');
  parts.push(key);
  return parts.join('+');
}

function isEditable(el) {
  if (!el) return false;
  if (el.isContentEditable) return true;
  const tag = el.tagName;
  if (tag === 'TEXTAREA' || tag === 'SELECT') return true;
  if (tag !== 'INPUT') return false;
  return !['checkbox', 'radio', 'button', 'submit', 'reset', 'range', 'color'].includes(el.type);
}

function onKeyDown(e) {
  const chord = chordOf(e);
  if (!chord || !chords.has(chord.toLowerCase())) return;

  // Digits, Enter, Delete and Backspace belong to the text field that has focus.
  const plain = !chord.includes('+') && !/^F\d+$/.test(chord) && chord !== 'Escape';
  if (plain && isEditable(e.target)) return;

  e.preventDefault();
  e.stopPropagation();
  if (target) target.invokeMethodAsync('OnHotkey', chord);
}

export function start(dotNetRef, list) {
  target = dotNetRef;
  update(list);
  if (!listener) {
    listener = onKeyDown;
    window.addEventListener('keydown', listener, true);
  }
}

export function update(list) {
  chords = new Set((list || []).map((c) => c.toLowerCase()));
}

export function stop() {
  if (listener) window.removeEventListener('keydown', listener, true);
  listener = null;
  target = null;
  chords = new Set();
}
