/*
 * Consulens support chat (REQ-SUP-016; Platform for now as in D-108).
 * Public website (WordPress footer):
 *   <script src="https://<hub>/widget/embed.js" data-privacy-url="https://consulens.online/privacy-policy/" async></script>
 * Platform (_Layout.cshtml, signed-in customers): add data-name and data-email of the signed-in customer, so the form
 * is already filled in. They travel in the URL fragment (#...), which the browser never sends to any server.
 * The chat runs in an iframe served by the Hub: this page cannot read it and the Hub runs nothing of this page.
 */
(function () {
  var script = document.currentScript;
  if (!script || window.__consulensChat) return;
  window.__consulensChat = true;
  var origin = new URL(script.src).origin;
  var privacy = script.getAttribute('data-privacy-url') || '';
  var name = (script.getAttribute('data-name') || '').trim();
  var email = (script.getAttribute('data-email') || '').trim();

  function start() {
    var frame = document.createElement('iframe');
    var prefill = name || email ? '#' + new URLSearchParams({ name: name, email: email }).toString() : '';
    frame.src = origin + '/widget.html?privacy=' + encodeURIComponent(privacy) + prefill;
    frame.title = 'Chat di assistenza Consulens';
    frame.setAttribute('allow', 'clipboard-write');
    frame.style.cssText = 'position:fixed;right:20px;bottom:90px;width:380px;max-width:calc(100vw - 40px);height:600px;' +
      'max-height:calc(100vh - 120px);border:0;border-radius:12px;box-shadow:0 12px 40px rgba(16,42,84,.25);z-index:2147483646;display:none;background:#fff';

    var button = document.createElement('button');
    button.type = 'button';
    button.setAttribute('aria-label', 'Apri la chat di assistenza');
    button.setAttribute('aria-expanded', 'false');
    button.innerHTML = '<svg width="28" height="28" viewBox="0 0 24 24" fill="#fff" aria-hidden="true"><path d="M7.29 20.3 2 22l1.7-5.29A9.96 9.96 0 0 1 2 11C2 5.48 6.48 1 12 1s10 4.48 10 10-4.48 10-10 10a9.96 9.96 0 0 1-4.71-.7Z"/></svg>';
    button.style.cssText = 'position:fixed;right:20px;bottom:20px;width:60px;height:60px;border-radius:50%;border:0;cursor:pointer;' +
      'background:#2f6fdb;box-shadow:0 6px 20px rgba(16,42,84,.3);z-index:2147483647;display:grid;place-items:center';
    button.addEventListener('click', function () {
      var open = frame.style.display === 'none';
      frame.style.display = open ? 'block' : 'none';
      button.setAttribute('aria-expanded', String(open));
      button.setAttribute('aria-label', open ? 'Chiudi la chat di assistenza' : 'Apri la chat di assistenza');
      // The chat counts a reply as read only while it is open (D-093): otherwise the reply also goes by email.
      if (frame.contentWindow) frame.contentWindow.postMessage({ consulensChat: open ? 'open' : 'closed' }, origin);
    });

    document.body.appendChild(frame);
    document.body.appendChild(button);
  }

  // In <head> (as Tidio was in the Platform) the page body may not exist yet.
  if (document.body) start();
  else document.addEventListener('DOMContentLoaded', start);
})();
