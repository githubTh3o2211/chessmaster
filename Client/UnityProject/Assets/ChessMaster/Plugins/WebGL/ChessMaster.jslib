// Browser-Bruecke: WebSocket, Stockfish-Worker, Speicher, Zwischenablage.
var ChessMasterLib = {
  $CM: { sockets: {}, engine: null, syncing: false, syncAgain: false, emit: function (method, text) { SendMessage('WebBridge', method, text); } },

  CM_SocketOpen: function (id, urlPtr) {
    var url = UTF8ToString(urlPtr), closed = false;
    function close(reason) { if (closed) return; closed = true; delete CM.sockets[id]; CM.emit('OnSocketClosed', id + '\n' + (reason || 'closed')); }
    try {
      var ws = new WebSocket(url);
      CM.sockets[id] = ws;
      ws.onopen = function () { CM.emit('OnSocketOpened', '' + id); };
      ws.onmessage = function (e) { if (typeof e.data === 'string') CM.emit('OnSocketMessage', id + '\n' + e.data); };
      ws.onclose = function (e) { close(e.reason); };
    } catch (e) { setTimeout(function () { close('blocked'); }, 0); }
  },
  CM_SocketSend: function (id, textPtr) { var ws = CM.sockets[id]; if (ws && ws.readyState === 1) ws.send(UTF8ToString(textPtr)); },
  CM_SocketClose: function (id) {
    var ws = CM.sockets[id]; if (!ws) return;
    ws.onopen = ws.onmessage = ws.onclose = null; delete CM.sockets[id]; ws.close();
  },

  CM_EngineStart: function (urlPtr) {
    if (CM.engine) CM.engine.terminate();
    try {
      CM.engine = new Worker(UTF8ToString(urlPtr));
      CM.engine.onmessage = function (e) { CM.emit('OnEngineLine', typeof e.data === 'string' ? e.data : '' + e.data); };
      CM.engine.onerror = function (e) { CM.emit('OnEngineFailed', e.message || 'Worker'); };
    } catch (e) { setTimeout(function () { CM.emit('OnEngineFailed', '' + e); }, 0); }
  },
  CM_EngineSend: function (textPtr) { if (CM.engine) CM.engine.postMessage(UTF8ToString(textPtr)); },
  CM_EngineStop: function () { if (CM.engine) { CM.engine.terminate(); CM.engine = null; } },

  // Schreibt nie zweimal gleichzeitig; Aenderungen waehrend eines Laufs loesen danach genau einen weiteren aus.
  CM_SyncStorage: function () {
    if (CM.syncing) { CM.syncAgain = true; return; }
    CM.syncing = true;
    var run = function () {
      CM.syncAgain = false;
      FS.syncfs(false, function (err) {
        if (err) console.warn('Speichern fehlgeschlagen', err);
        if (CM.syncAgain) run(); else CM.syncing = false;
      });
    };
    run();
  },
  CM_CopyText: function (textPtr) { if (navigator.clipboard) navigator.clipboard.writeText(UTF8ToString(textPtr)).catch(function () {}); },
  CM_Prompt: function (titlePtr, valuePtr) {
    var r = window.prompt(UTF8ToString(titlePtr), UTF8ToString(valuePtr)); r = r === null ? '' : r;
    var n = lengthBytesUTF8(r) + 1, p = _malloc(n); stringToUTF8(r, p, n); return p;
  }
};
autoAddDeps(ChessMasterLib, '$CM');
mergeInto(LibraryManager.library, ChessMasterLib);
