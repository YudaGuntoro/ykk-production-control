// Local development gateway: terminate HTTPS and forward API and Next.js traffic.
const fs = require("node:fs");
const https = require("node:https");
const http = require("node:http");
const path = require("node:path");

const directory = path.resolve(__dirname, "../local-https");
const server = https.createServer({
  key: fs.readFileSync(path.join(directory, "server-key.pem")),
  cert: fs.readFileSync(path.join(directory, "server-cert.pem")),
}, (req, res) => {
  const api = req.url === "/api" || req.url.startsWith("/api/");
  const upstream = http.request({ hostname: "127.0.0.1", port: api ? 5241 : 3000, method: req.method, path: req.url, headers: { ...req.headers, "x-forwarded-proto": "https", "x-forwarded-host": req.headers.host } }, (response) => {
    res.writeHead(response.statusCode || 502, response.headers);
    response.pipe(res);
  });
  upstream.on("error", () => { if (!res.headersSent) res.writeHead(502); res.end("Local application service is unavailable."); });
  req.pipe(upstream);
});

server.on("upgrade", (req, socket, head) => {
  const upstream = http.request({ hostname: "127.0.0.1", port: 3000, path: req.url, headers: req.headers });
  upstream.on("upgrade", (response, upstreamSocket, upstreamHead) => {
    socket.write(`HTTP/1.1 ${response.statusCode} ${response.statusMessage}\r\n${response.rawHeaders.reduce((headers, value, index, all) => index % 2 ? headers : `${headers}${value}: ${all[index + 1]}\r\n`, "")}\r\n`);
    if (head.length) upstreamSocket.write(head);
    if (upstreamHead.length) socket.write(upstreamHead);
    socket.pipe(upstreamSocket).pipe(socket);
  });
  upstream.on("error", () => socket.destroy());
  upstream.end();
});
server.listen(3443, "0.0.0.0", () => console.log("Local HTTPS gateway listening on port 3443"));
