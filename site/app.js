(() => {
  'use strict';

  document.documentElement.classList.add('js-enabled');

  const THEMES = {
    'inside-the-chip': {
      label: 'Inside the Chip',
      src: 'assets/live-inside-the-chip.jpg',
      alt: 'RevoScope™ dashboard in the Inside the Chip style',
      caption: 'Silicon-inspired layout with live CPU, GPU, memory, power and temperature cards.',
    },
    'event-horizon': {
      label: 'Event Horizon',
      src: 'assets/live-event-horizon.jpg',
      alt: 'RevoScope™ dashboard in the Event Horizon style',
      caption: 'Orbital dark gauge style with clean rings and high-contrast readouts.',
    },
    reactor: {
      label: 'Reactor',
      src: 'assets/live-reactor.jpg',
      alt: 'RevoScope™ dashboard in the Reactor style',
      caption: 'Core-energy dial layout built for quick peripheral glances on a second monitor.',
    },
    'night-city': {
      label: 'Night City',
      src: 'assets/live-night-city.jpg',
      alt: 'RevoScope™ dashboard in the Night City style',
      caption: 'Neon skyline aesthetic paired with crisp numeric telemetry.',
    },
    'instrument-cluster': {
      label: 'Instrument Cluster',
      src: 'assets/live-instrument-cluster.jpg',
      alt: 'RevoScope™ dashboard in the Instrument Cluster style',
      caption: 'Automotive cockpit gauges focused on temps, clocks, power and load.',
    },
    'retro-terminal': {
      label: 'Retro Terminal',
      src: 'assets/live-retro-terminal.jpg',
      alt: 'RevoScope™ dashboard in the Retro Terminal style',
      caption: 'Phosphor-inspired monospace telemetry screen with low visual clutter.',
    },
  };

  const DEVICE_CATALOG = [
    {
      id: 'batteries-mice',
      category: 'batteries',
      title: 'Wireless Mice (Battery Readout)',
      mode: 'Read-Only',
      readonly: true,
      keywords:
        'razer logitech steelseries corsair hyperx rapoo vt3s lamzu wlmouse glorious pulsar asus rog zowie vaxee finalmouse endgame hitscan g-wolves atk vxe kysona attack shark redragon wireless battery',
      items: [
        '<strong>Major brands:</strong> Razer, Logitech G, SteelSeries, Corsair, HyperX, ASUS ROG',
        '<strong>Esports & boutique:</strong> Rapoo (incl. VT3S Max), LAMZU, WLmouse, Glorious, Pulsar, ZOWIE, VAXEE, Finalmouse, Endgame Gear, Hitscan, G-Wolves',
        '<strong>Value wireless:</strong> ATK, VXE, Kysona, Attack Shark, Redragon',
      ],
    },
    {
      id: 'batteries-audio-kb',
      category: 'batteries',
      title: 'Wireless Headsets, Keyboards & Controllers',
      mode: 'Read-Only',
      readonly: true,
      keywords:
        'logitech centurion g735 audeze maxwell astro a50 a20 razer sony inzone pulse gold platinum turtle beach stealth 700 600 roccat syn jbl quantum keychron nuphy akko dualsense dualshock ds4 switch pro xbox xinput bluetooth android phone battery',
      items: [
        '<strong>Headsets:</strong> Logitech Centurion / G735, Audeze Maxwell / Maxwell 2, ASTRO A50 X / Gen 5 / Gen 4 / Gen 3 / A20, Razer, Sony INZONE / PULSE 3D / Gold / Platinum, Turtle Beach Stealth 700 / 600 Gen 3, ROCCAT Syn Max Air, JBL Quantum',
        '<strong>Keyboards:</strong> Razer, Keychron Link, NuPhy, Akko',
        '<strong>Controllers & Other:</strong> DualSense / Edge, DualShock 4, Switch Pro, Xbox XInput, Windows Bluetooth battery devices, and your paired Android phone battery',
      ],
    },
    {
      id: 'headsets-control',
      category: 'headsets',
      title: 'Headset Hardware Controls',
      mode: 'PC & Phone',
      readonly: false,
      keywords:
        'audeze maxwell steelseries arctis nova 7 5 pro logitech g533 g535 g633 g635 g733 g933 g935 corsair void hs70 hyperx cloud 3 sidetone chatmix eq auto-shutoff',
      items: [
        '<strong>Audeze:</strong> Maxwell / Maxwell 2 (sidetone w/ read-before-write guard, auto-shutoff, EQ 1–10, mic noise filter, read-only ChatMix)',
        '<strong>SteelSeries:</strong> Arctis Nova 7 / 7+ / 5 / Pro Wireless',
        '<strong>Logitech G:</strong> G533, G535, G633, G635, G733, G933, G935',
        '<strong>Corsair & HyperX:</strong> VOID, HS70, HyperX Cloud 3 wired',
      ],
    },
    {
      id: 'mice-control',
      category: 'mice',
      title: 'Mouse DPI & Polling Rate Controls',
      mode: 'PC & Phone',
      readonly: false,
      keywords:
        'razer basilisk viper deathadder orochi v2 2026 wired wireless logitech hid++ g502 asus rog tuf steelseries aerox rival prime sensei dpi polling rate steps mouse guard',
      items: [
        '<strong>Razer:</strong> ~35+ wireless + 22 wired models + Orochi V2 (2026)',
        '<strong>Logitech G:</strong> HID++ 2.0 wireless and wired mice',
        '<strong>ASUS:</strong> ROG / TUF (11 models — full read/write DPI, stages, polling rate)',
        '<strong>SteelSeries:</strong> 18 PIDs across Aerox 3/5, Rival 3, Prime, Sensei TEN',
      ],
    },
    {
      id: 'keyboards-control',
      category: 'keyboards',
      title: 'Keyboard Page Controls',
      mode: 'PC & Phone',
      readonly: false,
      keywords: 'logitech hid++ razer keyboard fn-lock fnlock polling lighting brightness repeat delay speed keychron nuphy akko',
      items: [
        '<strong>Logitech HID++ 2.0:</strong> polling rate, Fn-lock, lighting',
        '<strong>Razer:</strong> keyboard brightness',
        '<strong>All keyboards (PC):</strong> Windows repeat delay/speed & live test box',
      ],
    },
    {
      id: 'mics-control',
      category: 'mics',
      title: 'USB Microphone Controls',
      mode: 'PC & Phone',
      readonly: false,
      keywords: 'hyperx quadcast s duocast led shure mv7 mv7+ mv6 mvx2u gain mute hpf high-pass filter microphone mic usb',
      items: [
        '<strong>HyperX:</strong> QuadCast S / DuoCast (LED color presets)',
        '<strong>Shure:</strong> MV7+ / MV6 / MVX2U (hardware gain, mute, high-pass filter)',
      ],
    },
  ];

  // Mobile nav drawer
  const navToggle = document.getElementById('nav-toggle');
  const mobileMenu = document.getElementById('mobile-menu');
  if (navToggle && mobileMenu) {
    navToggle.addEventListener('click', () => {
      const open = mobileMenu.classList.toggle('open');
      navToggle.setAttribute('aria-expanded', String(open));
    });
    mobileMenu.querySelectorAll('a').forEach((link) => {
      link.addEventListener('click', () => {
        mobileMenu.classList.remove('open');
        navToggle.setAttribute('aria-expanded', 'false');
      });
    });
  }

  // Interactive 6-theme switcher
  const themeBtns = Array.from(document.querySelectorAll('.theme-btn'));
  const themeImg = document.getElementById('theme-preview-img');
  const themeName = document.getElementById('theme-preview-name');
  const themeDesc = document.getElementById('theme-preview-desc');
  if (themeBtns.length && themeImg) {
    themeBtns.forEach((btn) => {
      btn.addEventListener('click', () => {
        const key = btn.getAttribute('data-theme');
        const info = THEMES[key];
        if (!info) return;
        themeBtns.forEach((b) => b.setAttribute('aria-selected', String(b === btn)));
        themeImg.src = info.src;
        themeImg.alt = info.alt;
        themeImg.setAttribute('data-caption', `${info.label} — ${info.caption}`);
        if (themeName) themeName.textContent = info.label;
        if (themeDesc) themeDesc.textContent = info.caption;
      });
    });
  }

  // Feature pillar tabs
  const tabBtns = Array.from(document.querySelectorAll('.tab-btn'));
  const tabPanels = Array.from(document.querySelectorAll('.tab-panel'));
  function activateTab(btn) {
    const targetId = btn.getAttribute('aria-controls');
    tabBtns.forEach((b) => {
      const selected = b === btn;
      b.setAttribute('aria-selected', String(selected));
      b.setAttribute('tabindex', selected ? '0' : '-1');
    });
    tabPanels.forEach((p) => {
      p.classList.toggle('active', p.id === targetId);
    });
  }
  if (tabBtns.length && tabPanels.length) {
    tabBtns.forEach((btn, idx) => {
      btn.addEventListener('click', () => activateTab(btn));
      btn.addEventListener('keydown', (e) => {
        if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
          e.preventDefault();
          const dir = e.key === 'ArrowRight' ? 1 : -1;
          const next = tabBtns[(idx + dir + tabBtns.length) % tabBtns.length];
          activateTab(next);
          next.focus();
        }
      });
    });
  }

  // Privacy-friendly click-to-play walkthrough video
  const videoFacade = document.getElementById('video-facade');
  const videoShell = document.getElementById('video-player-slot');
  if (videoFacade && videoShell) {
    videoFacade.addEventListener('click', () => {
      const iframe = document.createElement('iframe');
      iframe.src = 'https://www.youtube-nocookie.com/embed/4kvnKW7lPNA?autoplay=1&rel=0';
      iframe.title = 'RevoScope™ Complete Feature Walkthrough';
      iframe.allow =
        'accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture; web-share';
      iframe.allowFullscreen = true;
      iframe.loading = 'eager';
      videoShell.innerHTML = '';
      videoShell.appendChild(iframe);
    });
  }

  // Supported Devices Explorer
  const deviceGrid = document.getElementById('device-grid');
  const deviceSearch = document.getElementById('device-search');
  const deviceChips = Array.from(document.querySelectorAll('.device-chip'));
  let activeDeviceCat = 'all';

  function renderDevices() {
    if (!deviceGrid) return;
    const query = (deviceSearch ? deviceSearch.value : '').trim().toLowerCase();
    const terms = query ? query.split(/\s+/).filter(Boolean) : [];

    const filtered = DEVICE_CATALOG.filter((entry) => {
      if (activeDeviceCat !== 'all' && entry.category !== activeDeviceCat) return false;
      if (!terms.length) return true;
      const haystack = `${entry.title} ${entry.keywords} ${entry.items.join(' ')}`.toLowerCase();
      return terms.every((t) => haystack.includes(t));
    });

    if (!filtered.length) {
      deviceGrid.innerHTML = `
        <div class="empty-state">
          No match for "<strong>${escapeHtml(query)}</strong>" in the supported list yet.
          Use <strong>Copy Device Info</strong> on the PC app's Mouse or System page and post it in <strong>#device-support</strong> on Discord.
        </div>
      `;
      return;
    }

    deviceGrid.innerHTML = filtered
      .map(
        (entry) => `
        <article class="device-card">
          <div class="device-card-head">
            <h3>${escapeHtml(entry.title)}</h3>
            <span class="mode-badge${entry.readonly ? ' readonly' : ''}">${escapeHtml(entry.mode)}</span>
          </div>
          <ul>${entry.items.map((item) => `<li>${item}</li>`).join('')}</ul>
        </article>
      `
      )
      .join('');
  }

  function escapeHtml(str) {
    return String(str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  if (deviceGrid) {
    renderDevices();
    if (deviceSearch) deviceSearch.addEventListener('input', renderDevices);
    deviceChips.forEach((chip) => {
      chip.addEventListener('click', () => {
        activeDeviceCat = chip.getAttribute('data-cat') || 'all';
        deviceChips.forEach((c) => c.setAttribute('aria-pressed', String(c === chip)));
        renderDevices();
      });
    });
  }

  // Searchable FAQ filter
  const faqSearch = document.getElementById('faq-search');
  const faqItems = Array.from(document.querySelectorAll('.faq-item'));
  const faqCount = document.getElementById('faq-count');
  if (faqItems.length) {
    const updateFaq = () => {
      const q = (faqSearch ? faqSearch.value : '').trim().toLowerCase();
      let shown = 0;
      faqItems.forEach((item) => {
        const match = !q || item.textContent.toLowerCase().includes(q);
        item.hidden = !match;
        if (match) shown++;
      });
      if (faqCount) {
        faqCount.textContent = q
          ? `Showing ${shown} of ${faqItems.length} answers`
          : `${faqItems.length} answers`;
      }
    };
    updateFaq();
    if (faqSearch) faqSearch.addEventListener('input', updateFaq);
  }

  // One-click Copy buttons
  document.querySelectorAll('[data-copy-target]').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const targetId = btn.getAttribute('data-copy-target');
      const el = targetId ? document.getElementById(targetId) : null;
      if (!el) return;
      const text = (el.textContent || '').trim();
      const orig = btn.textContent;
      try {
        await navigator.clipboard.writeText(text);
        btn.textContent = 'Copied!';
        btn.classList.add('copied');
      } catch {
        // Fallback for non-secure or restricted contexts
        const range = document.createRange();
        range.selectNodeContents(el);
        const sel = window.getSelection();
        if (sel) {
          sel.removeAllRanges();
          sel.addRange(range);
        }
        btn.textContent = 'Selected';
      }
      setTimeout(() => {
        btn.textContent = orig;
        btn.classList.remove('copied');
      }, 1800);
    });
  });

  // Fullscreen screenshot lightbox
  const lightbox = document.getElementById('lightbox');
  const lightboxImg = document.getElementById('lightbox-img');
  const lightboxCaption = document.getElementById('lightbox-caption');
  const lightboxClose = document.getElementById('lightbox-close');
  let lastTrigger = null;

  function openLightbox(imgEl) {
    if (!lightbox || !lightboxImg) return;
    lastTrigger = document.activeElement;
    lightboxImg.src = imgEl.currentSrc || imgEl.src;
    lightboxImg.alt = imgEl.alt || 'RevoScope™ screenshot';
    if (lightboxCaption) {
      lightboxCaption.textContent = imgEl.getAttribute('data-caption') || imgEl.alt || '';
    }
    lightbox.classList.add('open');
    lightbox.setAttribute('aria-hidden', 'false');
    if (lightboxClose) lightboxClose.focus();
  }

  function closeLightbox() {
    if (!lightbox) return;
    lightbox.classList.remove('open');
    lightbox.setAttribute('aria-hidden', 'true');
    if (lightboxImg) lightboxImg.src = '';
    if (lastTrigger && typeof lastTrigger.focus === 'function') {
      lastTrigger.focus();
    }
  }

  document.querySelectorAll('[data-zoom]').forEach((img) => {
    img.setAttribute('tabindex', '0');
    img.setAttribute('role', 'button');
    img.addEventListener('click', () => openLightbox(img));
    img.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' || e.key === ' ') {
        e.preventDefault();
        openLightbox(img);
      }
    });
  });

  if (lightbox) {
    lightbox.addEventListener('click', (e) => {
      if (e.target === lightbox) closeLightbox();
    });
  }
  if (lightboxClose) lightboxClose.addEventListener('click', closeLightbox);
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && lightbox && lightbox.classList.contains('open')) {
      closeLightbox();
    }
  });

  // Non-blocking GitHub Releases latest version updater
  // Uses /releases so beta prereleases resolve cleanly (skips drafts & -test tags).
  // Keeps static v1.47.2 fallback when offline, rate-limited, or unavailable.
  async function syncLatestRelease() {
    try {
      const resp = await fetch('https://api.github.com/repos/ItsJustRevo/revoscope/releases?per_page=10', {
        headers: { Accept: 'application/vnd.github+json' },
      });
      if (!resp.ok) return;
      const list = await resp.json();
      if (!Array.isArray(list)) return;

      const data = list.find((r) => r && !r.draft && /^v\d+\.\d+\.\d+$/i.test(String(r.tag_name || '')));
      if (!data) return;

      const tag = String(data.tag_name);
      const version = tag.replace(/^v/i, '');
      const assets = Array.isArray(data.assets) ? data.assets : [];
      const winAsset = assets.find((a) => /^RevoScope-Setup-.*\.exe$/i.test(a.name || ''));
      const apkAsset = assets.find((a) => /^RevoScope-Phone-.*\.apk$/i.test(a.name || ''));

      document.querySelectorAll('[data-version-badge]').forEach((el) => {
        el.textContent = `v${version}`;
      });
      if (data.html_url) {
        document.querySelectorAll('[data-release-notes]').forEach((el) => {
          el.href = data.html_url;
        });
      }
      if (winAsset && winAsset.browser_download_url) {
        document.querySelectorAll('[data-download-win]').forEach((el) => {
          el.href = winAsset.browser_download_url;
        });
        const winMeta = document.getElementById('dl-win-file');
        if (winMeta) winMeta.textContent = winAsset.name;
        const cmdHash = document.getElementById('cmd-win-hash');
        if (cmdHash) cmdHash.textContent = `Get-FileHash ${winAsset.name}`;
        const cmdAttest = document.getElementById('cmd-attest');
        if (cmdAttest) cmdAttest.textContent = `gh attestation verify ${winAsset.name} --repo ItsJustRevo/revoscope`;
      }
      if (apkAsset && apkAsset.browser_download_url) {
        document.querySelectorAll('[data-download-apk]').forEach((el) => {
          el.href = apkAsset.browser_download_url;
        });
        const apkMeta = document.getElementById('dl-apk-file');
        if (apkMeta) apkMeta.textContent = apkAsset.name;
      }
      const body = String(data.body || '');
      const winHashMatch = body.match(/([0-9A-Fa-f]{64})\s+RevoScope-Setup-/);
      if (winHashMatch) {
        const winHashEl = document.getElementById('hash-win');
        if (winHashEl) winHashEl.textContent = winHashMatch[1].toUpperCase();
        const winHashLabel = document.getElementById('hash-win-label');
        if (winHashLabel) winHashLabel.textContent = `Expected Windows Installer SHA-256 (v${version})`;
      }
      const apkHashMatch = body.match(/([0-9A-Fa-f]{64})\s+RevoScope-Phone-/);
      if (apkHashMatch) {
        const apkHashEl = document.getElementById('hash-apk');
        if (apkHashEl) apkHashEl.textContent = apkHashMatch[1].toUpperCase();
        const apkHashLabel = document.getElementById('hash-apk-label');
        if (apkHashLabel) apkHashLabel.textContent = `Expected Android APK SHA-256 (v${version})`;
      }
    } catch {
      // Silently preserve static fallback links & version
    }
  }

  syncLatestRelease();
})();
