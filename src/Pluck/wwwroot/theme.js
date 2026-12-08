// Runs before the page paints. The theme arrives in the address, and later changes arrive as a message.
(() => {
  const apply = (theme) => {
    document.documentElement.dataset.theme = ['indigo', 'light'].includes(theme) ? theme : 'mono';
  };
  apply(new URLSearchParams(location.search).get('theme'));
  window.chrome?.webview?.addEventListener('message', ({ data }) => {
    if (data.type === 'theme') apply(data.theme);
  });
})();
