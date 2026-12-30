const shapes={
  logo:'<path fill="white" stroke="none" d="M14.1 3.8a8.55 8.55 0 1 0 6.2 12.4A8.1 8.1 0 0 1 14.1 3.8Z"/><path fill="white" stroke="none" d="M17.5 3q.5 4 4.5 4.6-4 .5-4.5 4.5Q17 8 13 7.6q4-.6 4.5-4.6"/>',
  pc:'<rect x="2" y="4" width="20" height="14" rx="2.3"/><path d="M12 18v3m-4 0h8"/>',
  devices:'<rect x="2" y="4" width="16" height="13" rx="2"/><path d="M9 17v3m-3 0h5"/><rect x="15" y="9" width="7" height="12" rx="1.7" fill="var(--navbg)"/>',
  phone:'<rect x="5" y="2" width="14" height="20" rx="3"/><path d="M10.5 18.5h3"/>',
  user:'<circle cx="12" cy="7.6" r="4.2"/><path d="M3.7 21a8.4 7 0 0 1 16.6 0"/>',
  tune:'<path d="M3 6h3m5 0h10M3 12h10m5 0h3M3 18h5m5 0h8"/><circle cx="8.5" cy="6" r="2.3"/><circle cx="15.5" cy="12" r="2.3"/><circle cx="10.5" cy="18" r="2.3"/>',
  star:'<path d="m12 2.6 2.92 5.98 6.6.92-4.8 4.62 1.16 6.58L12 17.58 6.12 20.7l1.16-6.58L2.48 9.5l6.6-.92Z"/>',
  arrow:'<path d="M4 12h16m-6-6 6 6-6 6"/>',
  right:'<path d="m9 5 7 7-7 7"/>',
  clock:'<path d="M3 11a9 9 0 1 1 2 7m-2-7V5m0 6h6m3-4v5l3 2"/>',
  refresh:'<path d="M20.7 10A9 9 0 0 0 4.3 7.5L3 10m0 0h5m-5 0V5m.3 9a9 9 0 0 0 16.4 2.5L21 14m0 0h-5m5 0v5"/>',
  signal:'<path stroke-width="2.7" d="M4 20v-2m5 2v-6m5 6V9m5 11V4"/>',
  net:'<circle cx="12" cy="4.7" r="2.7"/><circle cx="5" cy="18" r="2.7"/><circle cx="19" cy="18" r="2.7"/><path d="M10 7 6.2 15M14 7l3.8 8M8 18h8"/>',
  check:'<path d="m4 12 5 5L20 6"/>',
  close:'<path d="m5 5 14 14M5 19 19 5"/>',
  add:'<path d="M4 12h16M12 4v16"/>',
  more:'<g stroke-width="3"><path d="M5 12h.01M12 12h.01M19 12h.01"/></g>',
  search:'<circle cx="10.5" cy="10.5" r="7"/><path d="m16 16 5 5"/>',
  help:'<circle cx="12" cy="12" r="9.2"/><path d="M8.9 9a3.1 2.8 0 1 1 5.2 2.1C13 12 12 12 12 13.5m0 3.2h.01"/>',
  key:'<rect x="1.7" y="5" width="20.6" height="14" rx="2.5"/><path d="M5 9h.01M8.5 9h.01M12 9h.01M15.5 9h.01M19 9h.01M5 12h.01M8.5 12h.01M12 12h.01M15.5 12h.01M19 12h.01M8 15.2h8"/>',
  mouse:'<rect x="5" y="2" width="14" height="20" rx="7"/><path d="M12 6v3"/>',
  stats:'<path d="M2 13h5l3-9 4 16 3-10 2 3h3"/>',
  quit:'<path d="M7.5 4.9a8.8 8.8 0 1 0 9 0M12 2v10"/>',
  moon:'<path d="M20.5 14A9 9 0 0 1 10 3.4 9 9 0 1 0 20.5 14Z"/>',
  info:'<circle cx="12" cy="12" r="9.2"/><path d="M12 16v-5M12 7.5h.01"/>',
  edit:'<path d="m4 15-1 6 6-1L21 8l-5-5Zm9-9 5 5"/>',
  lock:'<rect x="4" y="10" rx="2.1" width="16" height="11"/><path d="M7 10V7a5 5 0 1 1 10 0v3m-5 4v3"/>',
  game:'<path d="M8 6h8q4 0 5 7t-2 6q-1 0-4-3H9q-3 3-4 3-3 1-2-6t5-7ZM6 11h4M8 9v4m7-1h.1M18 10h.1"/>',
  rotate:'<rect x="2" y="5" width="20" height="14" rx="2.5"/><path d="M18 10v4"/>',
  cursor:'<path fill="currentColor" stroke="#fff" d="M4 2v17l4.5-4 3 6.5 3.5-1.7-3-6.3h6Z"/>',
  down:'<path d="m5 9 7 7 7-7"/>',
  wifi:'<path d="M2 8a17 17 0 0 1 20 0M5.5 12a11 11 0 0 1 13 0M9 16a5.1 5.1 0 0 1 6 0m-3 3h.01"/>'
};
function ic(name,n=21,fill='none'){
  return '<svg aria-hidden="true" width="'+n+'" height="'+n+'" viewBox="0 0 24 24" fill="'+fill+'" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">'+shapes[name]+'</svg>';
}
function logo(){return '<span class="logo">'+ic('logo',28)+'</span>'}
function esc(value){return String(value==null?'':value).replace(/[<>&"']/g,c=>({'<':'&lt;','>':'&gt;','&':'&amp;','"':'&quot;',"'":'&#39;'}[c]))}
function btn(a,icon,label,cls='icon',n=21){return '<button class="'+cls+'" data-act="'+a+'" aria-label="'+esc(label)+'">'+ic(icon,n)+'</button>'}
