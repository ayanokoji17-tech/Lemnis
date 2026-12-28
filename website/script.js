(() => {
  const root = document.documentElement;
  const themeBtn = document.getElementById('themeToggle');
  try {
    const saved = localStorage.getItem('lemnis.siteTheme');
    if (saved === 'dark' || saved === 'light') root.dataset.theme = saved;
    else if (matchMedia('(prefers-color-scheme: dark)').matches) root.dataset.theme = 'dark';
  } catch {}
  themeBtn?.addEventListener('click', () => {
    const next = root.dataset.theme === 'dark' ? 'light' : 'dark';
    root.dataset.theme = next;
    try { localStorage.setItem('lemnis.siteTheme', next); } catch {}
  });

  // Interactive demo window controls
  const addr = document.getElementById('demoAddr');
  const title = document.getElementById('demoPageTitle');
  const spaceName = document.getElementById('demoSpaceName');
  const demoPage = document.getElementById('demoPage');
  const darkBtn = document.getElementById('demoDarkBtn');

  document.querySelectorAll('#demoPins .pin').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#demoPins .pin').forEach(b => b.classList.remove('active'));
      btn.classList.add('active');
      if (addr) addr.textContent = btn.dataset.url || '';
      if (title) title.textContent = btn.dataset.title || 'Lemnis';
    });
  });

  document.querySelectorAll('#demoSpaces .sp').forEach(sp => {
    sp.addEventListener('click', () => {
      document.querySelectorAll('#demoSpaces .sp').forEach(b => b.classList.remove('active'));
      sp.classList.add('active');
      if (spaceName) spaceName.textContent = `${sp.dataset.space} Space · Local-first`;
    });
  });

  darkBtn?.addEventListener('click', () => {
    const on = demoPage?.classList.toggle('site-dark');
    darkBtn.textContent = on ? '☀' : '☾';
  });

  document.querySelectorAll('.seg button').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.seg button').forEach(b => b.classList.remove('active'));
      btn.classList.add('active');
      const mind = btn.dataset.view === 'mind';
      const cEl = document.getElementById('demoClassic');
      const mEl = document.getElementById('demoMind');
      if (cEl) cEl.hidden = mind;
      if (mEl) mEl.hidden = !mind;
    });
  });

  const island = document.getElementById('demoIsland');
  const islandLabel = document.getElementById('islandLabel');
  let playing = true;
  island?.addEventListener('click', () => {
    playing = !playing;
    if (islandLabel) islandLabel.textContent = playing ? '♫ Focus Flow — Playing' : '⏸ Focus Flow — Paused';
  });

  // Scroll reveal
  const io = new IntersectionObserver(entries => {
    entries.forEach(e => {
      if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); }
    });
  }, { threshold: 0.12 });
  document.querySelectorAll('.reveal').forEach(el => io.observe(el));
})();
