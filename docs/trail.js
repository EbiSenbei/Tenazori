// ページの余白を縫う線を引き、スクロールに合わせてカーソルになぞらせる。
(() => {
  const main = document.querySelector('main'), trail = document.querySelector('.trail'), goal = document.getElementById('goal');
  const recorded = trail.querySelector('.recorded'), replayed = trail.querySelector('.replayed');
  const cursor = trail.querySelector('.cursor'), start = trail.querySelector('.start');
  const still = matchMedia('(prefers-reduced-motion: reduce)');
  let length = 0, queued = false;

  function build() {
    if (getComputedStyle(trail).display === 'none') { length = 0; return; }
    const area = main.getBoundingClientRect(), inner = main.querySelector('.wrap').getBoundingClientRect();
    const gap = Math.min(56, (inner.left - area.left) / 2);
    const sides = [inner.left - area.left - gap, inner.right - area.left + gap];
    const tops = [...main.querySelectorAll('section')].map(s => s.getBoundingClientRect().top - area.top);
    const bend = 64;
    let side = 0, d = `M${sides[0]} 56`;
    // 場面の境目の余白で、左右の端を入れ替わる
    for (const y of tops.slice(1)) {
      const from = sides[side], to = sides[side = 1 - side];
      d += `V${y - bend}C${from} ${y + 10} ${to} ${y - 10} ${to} ${y + bend}`;
    }
    const button = goal.getBoundingClientRect(), x = button.right - area.left + 16, y = button.top - area.top + button.height / 2;
    d += `V${y - 130}C${sides[side]} ${y - 20} ${x + 260} ${y - 4} ${x} ${y}`;
    recorded.setAttribute('d', d); replayed.setAttribute('d', d);
    start.setAttribute('cx', sides[0]); start.setAttribute('cy', 56);
    length = replayed.getTotalLength();
    replayed.style.strokeDasharray = length;
    follow();
  }

  function follow() {
    queued = false;
    if (!length) return;
    const top = main.getBoundingClientRect().top + scrollY;
    const progress = Math.min(1, scrollY / Math.max(1, document.documentElement.scrollHeight - innerHeight));
    // 線は下へしか進まないので、画面内の目標の高さから位置を二分探索で求める
    const target = scrollY - top + innerHeight * (.55 + .45 * progress);
    let low = 0, high = length;
    if (still.matches || progress > .995) low = length;
    else for (let i = 0; i < 16; i++) {
      const middle = (low + high) / 2;
      if (replayed.getPointAtLength(middle).y < target) low = middle; else high = middle;
    }
    const point = replayed.getPointAtLength(low);
    replayed.style.strokeDashoffset = length - low;
    cursor.setAttribute('transform', `translate(${point.x} ${point.y})`);
  }

  addEventListener('scroll', () => { if (!queued) { queued = true; requestAnimationFrame(follow); } }, { passive: true });
  new ResizeObserver(build).observe(main);
  still.addEventListener('change', follow);
  build();
})();
