(function() {
    var bridge = window.__devflowCdp;
    var id = %CDP_ID%;
    if (bridge && Object.prototype.hasOwnProperty.call(bridge.replies, id)) {
        var r = bridge.replies[id];
        delete bridge.replies[id];
        return r;
    }
    return null;
})();
