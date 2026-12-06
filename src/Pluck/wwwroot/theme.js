// Runs before the page paints. The theme arrives in the address, and later changes arrive as a message.
(() => {
  const apply = (theme) => {
    document.documentElement.dataset.theme = theme === 'gold' ? 'gold' : 'indigo';
  };
  apply(new URLSearchParams(location.search).get('theme'));
  window.chrome?.webview?.addEventListener('message', ({ data }) => {
    if (data.type === 'theme') apply(data.theme);
  });
})();
