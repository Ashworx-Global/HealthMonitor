// Points the main button at the visitor's own system. Without this, it leads to the list of downloads.
const agent = navigator.userAgent;
const system = /Android/.test(agent) ? 'android' : /iPhone|iPad/.test(agent) ? null : /Mac/.test(agent) ? 'mac' : /Windows/.test(agent) ? 'windows' : /Linux/.test(agent) ? 'linux' : null;
const file = system && document.querySelector(`[data-system="${system}"] a`);
if (file) {
  const button = document.getElementById('download');
  button.href = file.href;
  button.textContent = 'Download for ' + file.querySelector('strong').textContent;
}
