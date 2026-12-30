// Phone vibration for the WebGL build (Android browsers support it; iPhones ignore it).
mergeInto(LibraryManager.library, {
  TopBinsVibrate: function (ms) {
    try {
      if (typeof navigator !== "undefined" && navigator.vibrate) navigator.vibrate(ms);
    } catch (e) { }
  }
});
