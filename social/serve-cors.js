// Minimal static server with permissive CORS — used only to hand image files
// to the Google Business Profile post composer (the page is https, so the
// fetch must be CORS-approved and loopback http is treated as trustworthy).
// Usage: node social/serve-cors.js   (serves social/out on 127.0.0.1:8099)
const http = require('http');
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, 'out');
const types = { '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webp': 'image/webp' };

http.createServer((req, res) => {
  const rel = decodeURIComponent(req.url.split('?')[0].split('#')[0]);
  const p = path.join(root, path.basename(rel));
  fs.readFile(p, (err, data) => {
    if (err) { res.writeHead(404, { 'Access-Control-Allow-Origin': '*' }); res.end('not found'); return; }
    res.writeHead(200, {
      'Content-Type': types[path.extname(p).toLowerCase()] || 'application/octet-stream',
      'Access-Control-Allow-Origin': '*',
      'Cache-Control': 'no-store'
    });
    res.end(data);
  });
}).listen(8099, '127.0.0.1', () => console.log('serving social/out on 127.0.0.1:8099'));
