/**
 * Google Play Tester Tracking & Auto-Presence Ping
 * Closed: Google Play 14-day testing phase has concluded.
 * All tracking and prompts are cleanly disabled without console errors.
 */
(function () {
    window.checkTesterPrompt = function () { };
    try {
        localStorage.setItem('khadamawy_tester_tracking_disabled', '1');
        const modal = document.getElementById('tester-identify-backdrop');
        if (modal) {
            modal.remove();
        }
    } catch (e) { }
})();
