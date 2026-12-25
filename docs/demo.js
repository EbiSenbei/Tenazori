// 枠の中のマウスの動きを記録し、なぞって再生する体験版。データはこのページの中だけで使う。
(() => {
  const LIMIT = 10000; // 記録できる長さ（ミリ秒）
  const $ = id => document.getElementById(id);
  const demo = document.querySelector('.demo'), canvas = $('pad'), g = canvas.getContext('2d');
  const recButton = $('demo-rec'), playButton = $('demo-play');
  const state = $('demo-state'), clock = $('demo-time'), hint = $('demo-hint');

  // 位置は枠に対する割合（0～1）で持ち、画面の幅が変わっても同じ形で描く
  let trace = sample(), mode = 'idle', started = 0, position = 0, frame = 0;

  function sample() {
    const points = [];
    for (let i = 0; i <= 150; i++) {
      const t = i / 150;
      points.push({ t: t * 3000, x: .12 + .76 * t, y: .45 - .27 * Math.sin(t * Math.PI * 3) * (1 - t * .4), down: i === 25 || i === 75 || i === 125 });
    }
    return points;
  }

  const length = () => trace.length ? trace[trace.length - 1].t : 0;
  const format = ms => `0:${(Math.floor(ms / 100) / 10).toFixed(1).padStart(4, '0')}`;

  function setMode(next, title, message) {
    mode = next;
    demo.dataset.state = next;
    state.textContent = title;
    hint.textContent = message;
    recButton.textContent = next === 'recording' ? '■ 記録を終了' : '● 記録';
    playButton.textContent = next === 'playing' ? '■ 中断' : '▶ 再生';
    recButton.disabled = next === 'playing';
    playButton.disabled = next === 'recording' || trace.length < 2;
  }

  function line(points, w, h, color, width) {
    if (points.length < 2) return;
    g.beginPath();
    points.forEach((p, i) => i ? g.lineTo(p.x * w, p.y * h) : g.moveTo(p.x * w, p.y * h));
    g.strokeStyle = color; g.lineWidth = width; g.lineJoin = g.lineCap = 'round';
    g.stroke();
  }

  function draw() {
    const w = canvas.clientWidth, h = canvas.clientHeight, ratio = window.devicePixelRatio || 1;
    if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
      canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio);
    }
    g.setTransform(ratio, 0, 0, ratio, 0, 0);
    g.clearRect(0, 0, w, h);
    const recording = mode === 'recording', past = recording ? trace : trace.filter(p => p.t <= position);
    if (!recording) line(trace, w, h, '#b9c8cc', 3);
    line(past, w, h, recording ? '#c42f36' : '#0c7f86', 4);
    for (const p of recording ? past : trace) {
      if (!p.down) continue;
      g.beginPath(); g.arc(p.x * w, p.y * h, 9, 0, Math.PI * 2);
      g.strokeStyle = recording ? '#c42f36' : p.t <= position ? '#0c7f86' : '#b9c8cc'; g.lineWidth = 3; g.stroke();
    }
    const tip = past[past.length - 1] || trace[0];
    if (tip && !recording) {
      g.save(); g.translate(tip.x * w, tip.y * h);
      g.beginPath();
      [[0, 0], [0, 21], [5, 16.5], [8.5, 24], [12.8, 22], [9.4, 14.8], [16, 14.2]].forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y));
      g.closePath(); g.fillStyle = '#fff'; g.strokeStyle = '#1d2a33'; g.lineWidth = 2; g.lineJoin = 'round'; g.fill(); g.stroke();
      g.restore();
    }
  }

  function record() {
    cancelAnimationFrame(frame);
    trace = []; position = 0; started = 0;
    clock.textContent = format(0);
    setMode('recording', '● 記録中', '枠の中で動かしたり、クリックしたりしてください（10 秒まで）');
    draw();
  }

  function stopRecording() {
    cancelAnimationFrame(frame);
    if (trace.length < 2) {
      trace = sample();
      setMode('idle', '見本', '動きがなかったので、見本に戻しました');
    } else {
      // 動きを止めてから終了するまでの時間も記録に含める
      trace.push({ ...trace[trace.length - 1], t: Math.min(performance.now() - started, LIMIT), down: false });
      setMode('idle', '記録しました', '「再生」を押すと、いまの動きをなぞります');
    }
    position = 0;
    clock.textContent = format(length());
    draw();
  }

  function tickRecording(now) {
    if (mode !== 'recording') return;
    const elapsed = now - started;
    clock.textContent = format(Math.min(elapsed, LIMIT));
    if (elapsed >= LIMIT) return stopRecording();
    frame = requestAnimationFrame(tickRecording);
  }

  function add(event, down) {
    if (mode !== 'recording') return;
    const now = performance.now();
    if (!started) { started = now; frame = requestAnimationFrame(tickRecording); }
    const box = canvas.getBoundingClientRect(), clamp = v => Math.min(1, Math.max(0, v));
    trace.push({ t: now - started, x: clamp((event.clientX - box.left) / box.width), y: clamp((event.clientY - box.top) / box.height), down });
    draw();
  }

  function play() {
    if (trace.length < 2) return;
    setMode('playing', '▶ 再生中', '');
    const begin = performance.now();
    const step = now => {
      if (mode !== 'playing') return;
      position = Math.min(Math.max(0, now - begin), length());
      clock.textContent = format(position);
      draw();
      if (position < length()) frame = requestAnimationFrame(step);
      else setMode('idle', '再生が終わりました', '「記録」を押して、この枠の中でマウスや指を動かしてみてください');
    };
    frame = requestAnimationFrame(step);
  }

  function stopPlaying() {
    cancelAnimationFrame(frame);
    setMode('idle', '中断しました', '「再生」を押すと、最初からなぞります');
  }

  canvas.addEventListener('pointermove', e => add(e, false));
  canvas.addEventListener('pointerdown', e => add(e, true));
  recButton.addEventListener('click', () => mode === 'recording' ? stopRecording() : record());
  playButton.addEventListener('click', () => mode === 'playing' ? stopPlaying() : play());
  addEventListener('keydown', e => { if (e.key === 'Escape') { if (mode === 'playing') stopPlaying(); else if (mode === 'recording') stopRecording(); } });
  new ResizeObserver(draw).observe(canvas);

  clock.textContent = format(length());
  draw();
  if (!matchMedia('(prefers-reduced-motion: reduce)').matches) play();
})();
