(function() {
    if (typeof chobitsu === 'undefined') return JSON.stringify({error: 'chobitsu not loaded'});
    // Replies are keyed by the bridge-unique wire id so CDP events, late replies and
    // overlapping commands can never be returned as the answer to another command.
    var bridge = window.__devflowCdp;
    if (!bridge) {
        bridge = window.__devflowCdp = { pending: Object.create(null), replies: Object.create(null) };
        bridge.onMessage = function(msg) {
            var hasPending = false;
            for (var key in bridge.pending) { hasPending = true; break; }
            if (!hasPending) return;
            var id;
            try { id = (typeof msg === 'string' ? JSON.parse(msg) : msg).id; } catch (e) { return; }
            if (id !== undefined && id !== null && bridge.pending[id]) {
                delete bridge.pending[id];
                bridge.replies[id] = msg;
            }
        };
    }
    chobitsu.setOnMessage(bridge.onMessage);
    var id = %CDP_ID%;
    delete bridge.replies[id];
    bridge.pending[id] = true;
    try {
        chobitsu.sendRawMessage('%CDP_MESSAGE%');
    } catch(e) {
        delete bridge.pending[id];
        return JSON.stringify({error: e.message});
    }
    return '__cdp_pending__';
})();
