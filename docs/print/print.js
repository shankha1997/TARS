// Fills page totals and TOC page numbers, and flags pages whose body overflows.
(function () {
  // Preview helper: ?p=N shows only page N (for page-by-page screenshots while authoring).
  var only = /[?&]p=(\d+)/.exec(location.search);
  if (only) {
    var st = document.createElement('style');
    st.textContent = 'body{background:#fff}.page{margin:0!important;box-shadow:none!important}.page:not(:nth-of-type(' + only[1] + ')){display:none}';
    document.head.appendChild(st);
  }
  function run() {
    var pages = Array.prototype.slice.call(document.querySelectorAll('.page'));
    var total = String(pages.length).padStart(2, '0');
    document.querySelectorAll('.total').forEach(function (el) { el.textContent = total; });

    document.querySelectorAll('[data-toc]').forEach(function (el) {
      var target = document.getElementById(el.getAttribute('data-toc'));
      if (!target) return;
      var page = target.closest('.page');
      el.textContent = String(pages.indexOf(page) + 1).padStart(2, '0');
    });

    var over = [];
    pages.forEach(function (p, i) {
      var b = p.querySelector('.body');
      if (!b) return;
      var limit = b.getBoundingClientRect().bottom + 1;
      var bad = Array.prototype.some.call(b.querySelectorAll('*'), function (el) {
        return el.getBoundingClientRect().bottom > limit;
      });
      if (bad || b.scrollHeight > b.clientHeight + 1) { p.classList.add('overflow'); over.push(i + 1); }
    });
    document.body.setAttribute('data-overflow', over.join(',') || 'none');
    document.body.setAttribute('data-pages', pages.length);
  }
  if (document.fonts && document.fonts.ready) document.fonts.ready.then(run); else window.addEventListener('load', run);
})();
