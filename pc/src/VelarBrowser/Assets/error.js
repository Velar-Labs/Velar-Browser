(function () {
  var params = new URLSearchParams(location.search);
  var target = params.get('url') || '';
  var code = params.get('code') || '';
  var safe = /^https?:\/\//i.test(target) ? target : '';
  document.getElementById('target').textContent = target;
  document.getElementById('code').textContent = code || 'desconhecido';
  if (code && /CERT|SSL|TLS/i.test(code)) {
    document.getElementById('message').textContent =
      'A conexão segura com este site não pôde ser verificada.';
  } else if (/NAME_NOT_RESOLVED|HOST_NAME/i.test(code)) {
    document.getElementById('message').textContent =
      'O endereço do site não foi encontrado. Confira se digitou corretamente.';
  } else if (/TIMEOUT|CONNECTION/i.test(code)) {
    document.getElementById('message').textContent =
      'O site demorou demais para responder ou recusou a conexão.';
  }
  document.getElementById('retry').addEventListener('click', function () {
    if (safe) location.href = safe;
  });
  document.getElementById('back').addEventListener('click', function () {
    if (history.length > 1) history.back();
  });
})();
