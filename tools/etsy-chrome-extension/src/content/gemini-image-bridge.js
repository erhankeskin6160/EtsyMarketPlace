// Etsy Copilot v2.8.0 — Gemini Web Görsel Köprüsü (0 API Token)
// Kullanıcı gemini.google.com sohbetine görsel sürüklediğinde / seçtiğinde / yapıştırdığında
// Gemini'nin kendi davranışını bozmadan dosyaları yakalar, Service Worker üzerinden VDS'e yükler
// (EXIF/pHash temizliği + 24s TTL) ve dönen https:// URL listesini sohbete tek tıkla (veya otomatik) ekler.

(() => {
  if (window.__etsyGeminiImageBridgeLoaded) return;
  window.__etsyGeminiImageBridgeLoaded = true;

  const MAX_FILES = 10;
  const MAX_FILE_BYTES = 10 * 1024 * 1024;
  const ALLOWED_TYPES = new Set(['image/jpeg', 'image/jpg', 'image/png', 'image/webp']);
  const DEDUPE_MS = 1200;

  let lastBatchSignature = '';
  let lastBatchAt = 0;
  let pillEl = null;
  let latestItems = [];

  function isAllowedImageFile(file) {
    if (!file) return false;
    if (file.type && ALLOWED_TYPES.has(file.type.toLowerCase())) return true;
    return /\.(jpe?g|png|webp)$/i.test(file.name || '');
  }

  function fileToBase64(file) {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => {
        const result = String(reader.result || '');
        const commaIdx = result.indexOf(',');
        resolve(commaIdx >= 0 ? result.slice(commaIdx + 1) : result);
      };
      reader.onerror = () => reject(new Error('Dosya okunamadı.'));
      reader.readAsDataURL(file);
    });
  }

  function ensurePill() {
    if (pillEl && document.body.contains(pillEl)) return pillEl;
    pillEl = document.createElement('div');
    pillEl.id = 'etsy-gemini-bridge-pill';
    pillEl.style.cssText = [
      'position:fixed',
      'right:20px',
      'bottom:84px',
      'z-index:2147483647',
      'background:#0f172a',
      'color:#f8fafc',
      'border:1px solid #334155',
      'border-radius:12px',
      'padding:10px 14px',
      'font:13px/1.4 system-ui,-apple-system,sans-serif',
      'box-shadow:0 12px 32px rgba(0,0,0,.45)',
      'max-width:340px',
      'display:flex',
      'flex-direction:column',
      'gap:8px'
    ].join(';');
    document.body.appendChild(pillEl);
    return pillEl;
  }

  function formatPromptText(items) {
    const lines = items.map((item, idx) => `${idx + 1}. ${item.url}`);
    return `Etsy taslağı için hazır (EXIF temizlenmiş) görsel URL'leri:\n${lines.join('\n')}`;
  }

  function findGeminiComposer() {
    return (
      document.querySelector('rich-textarea .ql-editor[contenteditable="true"]') ||
      document.querySelector('div[contenteditable="true"][role="textbox"]') ||
      document.querySelector('textarea')
    );
  }

  function insertIntoComposer(text) {
    const composer = findGeminiComposer();
    if (!composer) return false;
    composer.focus();

    if (composer.tagName === 'TEXTAREA') {
      const prefix = composer.value && !composer.value.endsWith('\n') ? '\n\n' : '';
      composer.value = `${composer.value}${prefix}${text}`;
      composer.dispatchEvent(new Event('input', { bubbles: true }));
      return true;
    }

    const prefix = (composer.innerText || '').trim().length > 0 ? '\n\n' : '';
    const inserted = document.execCommand && document.execCommand('insertText', false, `${prefix}${text}`);
    if (!inserted) {
      const p = document.createElement('p');
      p.textContent = `${prefix}${text}`;
      composer.appendChild(p);
    }
    composer.dispatchEvent(new InputEvent('input', { bubbles: true, data: text }));
    return true;
  }

  function renderPill({ state, message, items, warnings }) {
    const el = ensurePill();
    el.innerHTML = '';

    const header = document.createElement('div');
    header.style.cssText = 'display:flex;align-items:center;justify-content:space-between;gap:10px;';

    const text = document.createElement('span');
    text.textContent = message;
    text.style.color = state === 'error' ? '#fca5a5' : (state === 'ready' ? '#86efac' : '#e2e8f0');
    header.appendChild(text);

    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.textContent = '×';
    closeBtn.style.cssText = 'background:transparent;border:0;color:#94a3b8;font-size:18px;cursor:pointer;line-height:1;padding:0 2px;';
    closeBtn.onclick = () => el.remove();
    header.appendChild(closeBtn);
    el.appendChild(header);

    if (Array.isArray(warnings) && warnings.length > 0) {
      const warn = document.createElement('div');
      warn.textContent = warnings[0];
      warn.style.cssText = 'font-size:11px;color:#fcd34d;';
      el.appendChild(warn);
    }

    if (state === 'ready' && Array.isArray(items) && items.length > 0) {
      const btnRow = document.createElement('div');
      btnRow.style.cssText = 'display:flex;gap:8px;';

      const insertBtn = document.createElement('button');
      insertBtn.type = 'button';
      insertBtn.textContent = 'Sohbete Ekle';
      insertBtn.style.cssText = 'flex:1;background:#4f46e5;color:#fff;border:0;border-radius:8px;padding:7px 10px;font-weight:600;cursor:pointer;font-size:12px;';
      insertBtn.onclick = () => {
        const ok = insertIntoComposer(formatPromptText(items));
        if (ok) {
          insertBtn.textContent = 'Eklendi ✓';
        } else {
          navigator.clipboard?.writeText(formatPromptText(items)).catch(() => {});
          insertBtn.textContent = 'Panoya Kopyalandı ✓';
        }
      };

      const copyBtn = document.createElement('button');
      copyBtn.type = 'button';
      copyBtn.textContent = 'Kopyala';
      copyBtn.style.cssText = 'background:#1e293b;color:#e2e8f0;border:1px solid #475569;border-radius:8px;padding:7px 10px;cursor:pointer;font-size:12px;';
      copyBtn.onclick = async () => {
        try {
          await navigator.clipboard.writeText(formatPromptText(items));
          copyBtn.textContent = 'Kopyalandı ✓';
        } catch {
          copyBtn.textContent = 'Hata';
        }
      };

      btnRow.appendChild(insertBtn);
      btnRow.appendChild(copyBtn);
      el.appendChild(btnRow);
    }
  }

  async function handleFiles(fileList) {
    const validFiles = Array.from(fileList || []).filter(isAllowedImageFile).slice(0, MAX_FILES);
    if (validFiles.length === 0) return;

    const signature = validFiles.map((f) => `${f.name}:${f.size}`).join('|');
    const now = Date.now();
    if (signature === lastBatchSignature && now - lastBatchAt < DEDUPE_MS) return;
    lastBatchSignature = signature;
    lastBatchAt = now;

    const oversized = validFiles.find((f) => f.size > MAX_FILE_BYTES);
    if (oversized) {
      renderPill({
        state: 'error',
        message: `⚠️ ${oversized.name} 10 MB limitini aşıyor.`
      });
      return;
    }

    renderPill({
      state: 'loading',
      message: `⏳ ${validFiles.length} görsel VDS'e yükleniyor (EXIF temizleniyor)...`
    });

    try {
      const encoded = await Promise.all(
        validFiles.map(async (file, idx) => ({
          fileName: file.name || `image_${idx + 1}.jpg`,
          mimeType: file.type || 'image/jpeg',
          base64: await fileToBase64(file)
        }))
      );

      chrome.runtime.sendMessage(
        { action: 'SW_UPLOAD_MCP_IMAGES', files: encoded },
        (res) => {
          if (chrome.runtime.lastError) {
            renderPill({
              state: 'error',
              message: `⚠️ Eklenti hatası: ${chrome.runtime.lastError.message}`
            });
            return;
          }

          if (!res || !res.ok || !Array.isArray(res.items)) {
            renderPill({
              state: 'error',
              message: `⚠️ Yükleme başarısız: ${res?.error || 'Bilinmeyen hata'}`
            });
            return;
          }

          latestItems = res.items;
          if (res.autoInsertGeminiImageLinks) {
            insertIntoComposer(formatPromptText(latestItems));
          }

          renderPill({
            state: 'ready',
            message: res.autoInsertGeminiImageLinks
              ? `✅ ${latestItems.length} görsel eklendi (EXIF temizlendi)`
              : `✅ ${latestItems.length} görsel hazır (EXIF temizlendi)`,
            items: latestItems,
            warnings: res.warnings || []
          });
        }
      );
    } catch (err) {
      renderPill({
        state: 'error',
        message: `⚠️ ${err?.message || 'Görseller okunamadı.'}`
      });
    }
  }

  // Capture-phase: Gemini'nin kendi olay akışını kesinlikle kesmez veya değiştirmez
  document.addEventListener('change', (ev) => {
    const target = ev.target;
    if (target && target.tagName === 'INPUT' && target.type === 'file' && target.files?.length) {
      handleFiles(target.files);
    }
  }, true);

  document.addEventListener('drop', (ev) => {
    if (ev.dataTransfer?.files?.length) {
      handleFiles(ev.dataTransfer.files);
    }
  }, true);

  document.addEventListener('paste', (ev) => {
    const items = ev.clipboardData?.items;
    if (!items) return;
    const files = [];
    for (const item of items) {
      if (item.kind === 'file' && item.type.startsWith('image/')) {
        const f = item.getAsFile();
        if (f) files.push(f);
      }
    }
    if (files.length > 0) {
      handleFiles(files);
    }
  }, true);
})();
