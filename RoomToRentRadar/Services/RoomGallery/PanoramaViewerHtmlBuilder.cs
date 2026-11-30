using System.Text.Json;

namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Builds a self-contained HTML5 + WebGL equirectangular 360° panorama viewer document
/// with zero external CDN dependencies and strict URL validation/escaping (AC2).
/// </summary>
public sealed class PanoramaViewerHtmlBuilder : IPanoramaViewerHtmlBuilder
{
    public bool IsValidImageUrl(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return false;
        }

        return Uri.TryCreate(imageUrl.Trim(), UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public string Build(string imageUrl, string? caption = null)
    {
        if (!IsValidImageUrl(imageUrl))
        {
            throw new ArgumentException("A valid absolute HTTP(S) image URL is required for the 360° viewer.", nameof(imageUrl));
        }

        var safeUrlJson = JsonSerializer.Serialize(imageUrl.Trim());
        var safeCaptionJson = JsonSerializer.Serialize(caption?.Trim() ?? string.Empty);

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no" />
<style>
  * { box-sizing: border-box; margin: 0; padding: 0; user-select: none; -webkit-user-select: none; }
  html, body { width: 100%; height: 100%; overflow: hidden; background: #0B1120; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; color: #F8FAFC; }
  canvas { display: block; width: 100%; height: 100%; touch-action: none; cursor: grab; }
  canvas:active { cursor: grabbing; }
  #overlay {
    position: fixed; inset: 0; display: flex; flex-direction: column;
    align-items: center; justify-content: center; gap: 12px;
    background: rgba(11, 17, 32, 0.92); z-index: 10; transition: opacity 0.25s ease;
  }
  #overlay.hidden { opacity: 0; pointer-events: none; }
  .spinner {
    width: 36px; height: 36px; border: 3px solid rgba(255,255,255,0.2);
    border-top-color: #60A5FA; border-radius: 50%; animation: spin 0.8s linear infinite;
  }
  @keyframes spin { to { transform: rotate(360deg); } }
  #hint {
    position: fixed; bottom: 18px; left: 50%; transform: translateX(-50%);
    background: rgba(15, 23, 42, 0.78); padding: 8px 14px; border-radius: 999px;
    font-size: 12px; color: #E2E8F0; pointer-events: none; backdrop-filter: blur(6px);
    white-space: nowrap; max-width: 90%; overflow: hidden; text-overflow: ellipsis;
  }
  #errorBox {
    display: none; text-align: center; padding: 20px; max-width: 320px;
  }
  #errorBox button {
    margin-top: 12px; padding: 8px 18px; border: none; border-radius: 8px;
    background: #2563EB; color: #FFFFFF; font-weight: 600; cursor: pointer;
  }
</style>
</head>
<body>
<canvas id="glcanvas"></canvas>
<div id="overlay">
  <div id="loader" style="display:flex;flex-direction:column;align-items:center;gap:10px;">
    <div class="spinner"></div>
    <div style="font-size:13px;color:#CBD5E1;">Loading 360° panorama...</div>
  </div>
  <div id="errorBox">
    <div style="font-weight:700;font-size:15px;margin-bottom:6px;">Unable to load 360° photo</div>
    <div style="font-size:12px;color:#94A3B8;">Please check your network connection and try again.</div>
    <button onclick="loadTexture()">Retry</button>
  </div>
</div>
<div id="hint">Drag to look around 360° • Pinch or scroll to zoom</div>

<script>
(function () {
  const IMAGE_URL = {{safeUrlJson}};
  const CAPTION = {{safeCaptionJson}};
  const canvas = document.getElementById('glcanvas');
  const overlay = document.getElementById('overlay');
  const loader = document.getElementById('loader');
  const errorBox = document.getElementById('errorBox');
  const hint = document.getElementById('hint');
  if (CAPTION) {
    hint.textContent = CAPTION + ' • Drag to rotate 360°';
  }

  let yaw = 0;
  let pitch = 0;
  let fov = 75;
  const MIN_FOV = 35;
  const MAX_FOV = 105;

  const gl = canvas.getContext('webgl') || canvas.getContext('experimental-webgl');
  let useCanvas2D = !gl;
  let ctx2d = null;
  let loadedImg = null;
  let program = null;
  let texture = null;
  let uYaw, uPitch, uFov, uAspect;

  function initWebGL() {
    const vsSrc = `
      attribute vec2 aPos;
      varying vec2 vUv;
      void main() {
        vUv = aPos;
        gl_Position = vec4(aPos, 0.0, 1.0);
      }`;
    const fsSrc = `
      precision highp float;
      varying vec2 vUv;
      uniform sampler2D uTex;
      uniform float uYaw;
      uniform float uPitch;
      uniform float uFov;
      uniform float uAspect;
      const float PI = 3.14159265359;
      void main() {
        float halfFov = tan(radians(uFov) * 0.5);
        vec3 dir = normalize(vec3(vUv.x * halfFov * uAspect, vUv.y * halfFov, 1.0));
        float cp = cos(uPitch), sp = sin(uPitch);
        vec3 pDir = vec3(dir.x, dir.y * cp - dir.z * sp, dir.y * sp + dir.z * cp);
        float cy = cos(uYaw), sy = sin(uYaw);
        vec3 wDir = vec3(pDir.x * cy + pDir.z * sy, pDir.y, -pDir.x * sy + pDir.z * cy);
        float lon = atan(wDir.x, wDir.z);
        float lat = asin(clamp(wDir.y, -1.0, 1.0));
        vec2 texCoord = vec2(0.5 + lon / (2.0 * PI), 0.5 - lat / PI);
        gl_FragColor = texture2D(uTex, texCoord);
      }`;
    function compile(type, src) {
      const s = gl.createShader(type);
      gl.shaderSource(s, src);
      gl.compileShader(s);
      return s;
    }
    program = gl.createProgram();
    gl.attachShader(program, compile(gl.VERTEX_SHADER, vsSrc));
    gl.attachShader(program, compile(gl.FRAGMENT_SHADER, fsSrc));
    gl.linkProgram(program);
    gl.useProgram(program);

    const buf = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1, 1,-1, -1,1, -1,1, 1,-1, 1,1]), gl.STATIC_DRAW);
    const loc = gl.getAttribLocation(program, 'aPos');
    gl.enableVertexAttribArray(loc);
    gl.vertexAttribPointer(loc, 2, gl.FLOAT, false, 0, 0);

    uYaw = gl.getUniformLocation(program, 'uYaw');
    uPitch = gl.getUniformLocation(program, 'uPitch');
    uFov = gl.getUniformLocation(program, 'uFov');
    uAspect = gl.getUniformLocation(program, 'uAspect');
  }

  if (!useCanvas2D) {
    initWebGL();
  } else {
    ctx2d = canvas.getContext('2d');
  }

  function resize() {
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = Math.max(1, Math.floor(window.innerWidth * dpr));
    canvas.height = Math.max(1, Math.floor(window.innerHeight * dpr));
    if (!useCanvas2D) {
      gl.viewport(0, 0, canvas.width, canvas.height);
    }
    render();
  }

  function render() {
    if (!loadedImg) return;
    if (!useCanvas2D && texture) {
      gl.uniform1f(uYaw, yaw);
      gl.uniform1f(uPitch, pitch);
      gl.uniform1f(uFov, fov);
      gl.uniform1f(uAspect, canvas.width / Math.max(1, canvas.height));
      gl.drawArrays(gl.TRIANGLES, 0, 6);
    } else if (ctx2d) {
      const zoom = 75 / fov;
      const w = canvas.width * zoom * 2;
      const h = canvas.height * zoom;
      const offsetX = ((-yaw / (Math.PI * 2)) % 1 + 1) % 1;
      const drawX = -offsetX * w;
      const drawY = (canvas.height - h) / 2 + (pitch / (Math.PI / 2)) * (h * 0.35);
      ctx2d.clearRect(0, 0, canvas.width, canvas.height);
      ctx2d.drawImage(loadedImg, drawX, drawY, w, h);
      ctx2d.drawImage(loadedImg, drawX + w, drawY, w, h);
    }
  }

  window.zoomIn = function () { fov = Math.max(MIN_FOV, fov - 10); render(); };
  window.zoomOut = function () { fov = Math.min(MAX_FOV, fov + 10); render(); };
  window.resetView = function () { yaw = 0; pitch = 0; fov = 75; render(); };

  window.loadTexture = function () {
    loader.style.display = 'flex';
    errorBox.style.display = 'none';
    overlay.classList.remove('hidden');

    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = function () {
      loadedImg = img;
      if (!useCanvas2D) {
        try {
          if (texture) gl.deleteTexture(texture);
          texture = gl.createTexture();
          gl.bindTexture(gl.TEXTURE_2D, texture);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, img);
        } catch (e) {
          useCanvas2D = true;
          ctx2d = canvas.getContext('2d');
        }
      }
      overlay.classList.add('hidden');
      resize();
    };
    img.onerror = function () {
      loader.style.display = 'none';
      errorBox.style.display = 'block';
      overlay.classList.remove('hidden');
    };
    img.src = IMAGE_URL;
  };

  let dragging = false;
  let lastX = 0, lastY = 0;
  let pinchStartDist = 0;
  let pinchStartFov = fov;

  canvas.addEventListener('pointerdown', (e) => {
    dragging = true;
    lastX = e.clientX;
    lastY = e.clientY;
    canvas.setPointerCapture(e.pointerId);
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const dx = e.clientX - lastX;
    const dy = e.clientY - lastY;
    lastX = e.clientX;
    lastY = e.clientY;
    const sensitivity = (fov / 75) * 0.0055;
    yaw -= dx * sensitivity;
    pitch = Math.max(-1.42, Math.min(1.42, pitch + dy * sensitivity));
    render();
  });
  canvas.addEventListener('pointerup', () => { dragging = false; });
  canvas.addEventListener('pointercancel', () => { dragging = false; });

  canvas.addEventListener('wheel', (e) => {
    e.preventDefault();
    fov = Math.max(MIN_FOV, Math.min(MAX_FOV, fov + (e.deltaY > 0 ? 5 : -5)));
    render();
  }, { passive: false });

  canvas.addEventListener('touchstart', (e) => {
    if (e.touches.length === 2) {
      dragging = false;
      const dx = e.touches[0].clientX - e.touches[1].clientX;
      const dy = e.touches[0].clientY - e.touches[1].clientY;
      pinchStartDist = Math.hypot(dx, dy);
      pinchStartFov = fov;
    }
  }, { passive: true });
  canvas.addEventListener('touchmove', (e) => {
    if (e.touches.length === 2 && pinchStartDist > 0) {
      const dx = e.touches[0].clientX - e.touches[1].clientX;
      const dy = e.touches[0].clientY - e.touches[1].clientY;
      const dist = Math.hypot(dx, dy);
      const scale = pinchStartDist / Math.max(1, dist);
      fov = Math.max(MIN_FOV, Math.min(MAX_FOV, pinchStartFov * scale));
      render();
    }
  }, { passive: true });

  window.addEventListener('resize', resize);
  loadTexture();
})();
</script>
</body>
</html>
""";
    }
}
