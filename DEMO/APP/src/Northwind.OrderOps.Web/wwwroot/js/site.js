(() => {
  'use strict';

  // Catalog images fall back to the placeholder. The script is deferred, so images that already failed are checked too.
  const useFallback = (image) => {
    if (!image.dataset.fallback || image.dataset.fallbackApplied) {
      return;
    }

    image.dataset.fallbackApplied = 'true';
    image.src = image.dataset.fallback;
  };

  document.addEventListener('error', (event) => {
    if (event.target instanceof HTMLImageElement) {
      useFallback(event.target);
    }
  }, true);

  document.querySelectorAll('img[data-fallback]').forEach((image) => {
    if (image.complete && image.naturalWidth === 0) {
      useFallback(image);
    }
  });

  // Result pages of a POST have no address of their own, so "back" uses the history.
  document.querySelectorAll('[data-history-back]').forEach((button) => {
    if (window.history.length > 1) {
      button.hidden = false;
      button.addEventListener('click', () => window.history.back());
    }
  });
})();
