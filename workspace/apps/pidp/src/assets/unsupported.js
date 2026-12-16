/* eslint-disable no-var */
/* global $ */
/**
 * UNSUPPORTED BROWSERS
 * Angular no longer supports legacy browsers like Internet Explorer,
 * Edge (pre-Chromium), etc.; this page provides feedback to users
 * that their browser is out of date.
 */
(function () {
  function getBrowserByUserAgent() {
    var name;
    var userAgent = navigator.userAgent;

    if (userAgent.indexOf('Firefox') > -1) {
      name = 'Mozilla Firefox';
    } else if (userAgent.indexOf('SamsungBrowser') > -1) {
      name = 'Samsung Internet';
    } else if (
      userAgent.indexOf('Opera') > -1 ||
      userAgent.indexOf('OPR') > -1
    ) {
      name = 'Opera';
    } else if (userAgent.indexOf('Trident') > -1) {
      name = 'Microsoft Internet Explorer';
    } else if (userAgent.indexOf('Edge') > -1) {
      name = 'Microsoft Edge (Legacy)';
    } else if (userAgent.indexOf('Edg') > -1) {
      name = 'Microsoft Edge (Chromium)';
    } else if (userAgent.indexOf('Chrome') > -1) {
      name = 'Google Chrome Pre-Chromium';
    } else if (userAgent.indexOf('Safari') > -1) {
      name = 'Apple Safari';
    } else {
      name = 'Unknown';
    }

    return {
      name: name,
      userAgent: userAgent,
    };
  }

  $.get('/assets/environment.json')
    .then(
      function (configMap) {
        return configMap.apiEndpoint;
      },
      function () {
        return 'http://localhost:4200/api';
      },
    )
    .always(function (apiEndpoint) {
      var browser = getBrowserByUserAgent();
      var log = {
        message: 'Unsupported Browser: ' + browser.name,
        additionalInformation: JSON.stringify(
          browser.userAgent + window.location.search,
        ),
        logLevel: 1,
      };
      $.ajax({
        type: 'POST',
        url: apiEndpoint + '/client-logs',
        data: JSON.stringify(log),
        success: function () {
          console.log('Unsupported browser has been logged');
        },
        contentType: 'application/json; charset=utf-8',
        dataType: 'json',
      });
    });
})();
