import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

for (const project of ['Microsoft.Maui.DevFlow.Blazor', 'Microsoft.Maui.DevFlow.Blazor.Gtk']) {
    const scripts = new URL(`../../${project}/Resources/Scripts/`, import.meta.url);
    const send = readFileSync(new URL('cdp-send-receive.js', scripts), 'utf8');
    const read = readFileSync(new URL('cdp-read-response.js', scripts), 'utf8');

    test(`${project}: events, overlapping replies and late replies are isolated`, () => {
        let callback;
        const context = vm.createContext({
            window: {},
            chobitsu: {
                setOnMessage: handler => { callback = handler; },
                sendRawMessage: () => {}
            }
        });
        const sendId = id => vm.runInContext(send
            .replaceAll('%CDP_ID%', String(id))
            .replace('%CDP_MESSAGE%', JSON.stringify({ id, method: 'Runtime.evaluate' })), context);
        const readId = id => vm.runInContext(read.replaceAll('%CDP_ID%', String(id)), context);
        const reply = id => JSON.stringify({ id, result: { value: id } });

        sendId(1);
        callback(JSON.stringify({ method: 'Runtime.consoleAPICalled' }));
        assert.equal(readId(1), null);
        sendId(2);
        callback(reply(2));
        assert.equal(readId(1), null);
        callback(reply(1));
        assert.equal(readId(1), reply(1));
        assert.equal(readId(2), reply(2));
        assert.equal(readId(2), null);

        sendId(3);
        vm.runInContext('delete window.__devflowCdp.pending[3]; delete window.__devflowCdp.replies[3];', context);
        sendId(4);
        callback(reply(3));
        assert.equal(readId(4), null);
        assert.equal(readId(3), null);
        callback(reply(4));
        assert.equal(readId(4), reply(4));
        assert.deepEqual(Object.keys(context.window.__devflowCdp.pending), []);
        assert.deepEqual(Object.keys(context.window.__devflowCdp.replies), []);
    });
}
