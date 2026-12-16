/**
 * Checks if the browser is Internet Explorer or pre-Chromium Edge
 * and redirects to the unsupported browser notice page.
 */
(function () {
  function isIEOrPreChromiumEdge() {
    return !('reversed' in document.createElement('ol'));
  }

  if (isIEOrPreChromiumEdge()) {
    window.location.replace('/assets/unsupported.html?referrer=index');
  }
})();
