"""RTSP over TCP: a test-pattern video plus an ONVIF metadata track, for one login (HTTP Digest)."""
import re, os, struct, base64, hashlib, socketserver, threading, time, datetime
def nals(path):
    return [x for x in re.split(b'\0\0\0?\1', open(path, 'rb').read()) if x]
def serve(host, port, user, pw, codec, log):
    n = nals(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'v.' + codec))
    kind = (lambda x: x[0] & 31) if codec == 'h264' else (lambda x: (x[0] >> 1) & 63)
    params = [x for x in n if kind(x) in ((7, 8) if codec == 'h264' else (32, 33, 34))]
    frames = [x for x in n if kind(x) in ((1, 5) if codec == 'h264' else range(32))]
    b = [base64.b64encode(x).decode() for x in params]
    # Parameter sets are only in the SDP, so the picture appears only if the player uses them from there.
    fmtp = f'packetization-mode=1;sprop-parameter-sets={b[0]},{b[1]}' if codec == 'h264' else f'sprop-vps={b[0]}; sprop-sps={b[1]}; sprop-pps={b[2]}'
    sdp = (f'v=0\r\no=- 0 0 IN IP4 {host}\r\ns=x\r\nc=IN IP4 0.0.0.0\r\nt=0 0\r\nm=video 0 RTP/AVP 96\r\na=rtpmap:96 {codec.upper()}/90000\r\na=fmtp:96 {fmtp}\r\na=control:t0\r\n'
           'm=application 0 RTP/AVP 107\r\na=rtpmap:107 vnd.onvif.metadata/90000\r\na=control:t1\r\n')
    def fragments(x):
        h = 1 if codec == 'h264' else 2
        if len(x) < 1400: return [x]
        body, out = x[h:], []
        for i in range(0, len(body), 1300):
            f = (128 if i == 0 else 0) | (64 if i + 1300 >= len(body) else 0) | kind(x)
            out.append((bytes([x[0] & 0xe0 | 28, f]) if codec == 'h264' else bytes([x[0] & 0x81 | 49 << 1, x[1], f])) + body[i:i + 1300])
        return out
    class H(socketserver.StreamRequestHandler):
        def handle(s):
            chan, stop, lock = {}, threading.Event(), threading.Lock()
            def play():
                seq, i = [100, 65530], 0
                def send(t, parts, ts, last):
                    for k, p in enumerate(parts):
                        r = struct.pack('>BBHII', 128, (128 if last and k == len(parts) - 1 else 0) | (96, 107)[t], seq[t] & 65535, ts & 0xffffffff, 7) + p
                        seq[t] += 1
                        with lock: s.request.sendall(b'$' + bytes([chan[t]]) + struct.pack('>H', len(r)) + r)
                try:
                    while not stop.wait(0.1):
                        if 0 in chan: send(0, fragments(frames[i % len(frames)]), i * 9000, True)
                        if 1 in chan and i % 2 == 0:
                            x = -0.8 + (i % 40) / 40
                            t = datetime.datetime.utcnow().isoformat() + 'Z'
                            m = (f'<?xml version="1.0" encoding="UTF-8"?><tt:MetadataStream xmlns:tt="http://www.onvif.org/ver10/schema"><tt:VideoAnalytics><tt:Frame UtcTime="{t}"><tt:Object ObjectId="5"><tt:Appearance><tt:Shape>'
                                 f'<tt:BoundingBox left="{x:.3f}" top="0.5" right="{x + .4:.3f}" bottom="-0.5"/><tt:CenterOfGravity x="{x + .2:.3f}" y="0"/></tt:Shape></tt:Appearance></tt:Object></tt:Frame></tt:VideoAnalytics></tt:MetadataStream>').encode()
                            send(1, [m[:200], m[200:400], m[400:]], i * 9000, True)
                        if 1 in chan and i % 10 == 5:
                            # one event a second: a field with an object in it, motion on and off, a line crossing, and a sound level
                            j = i // 10
                            topic, src, data, op = [('RuleEngine/FieldDetector/ObjectsInside', 'Rule=Front lawn', f'IsInside={"true" if j % 16 < 8 else "false"};ObjectId=5', 'Changed'),
                                ('VideoSource/MotionAlarm', 'Source=vs1', f'State={"true" if j % 8 < 4 else "false"}', 'Changed' if j > 3 else 'Initialized'),
                                ('RuleEngine/LineDetector/Crossed', 'Rule=Driveway', 'ObjectId=5', 'Changed'), ('RuleEngine/CountAggregation/Counter', 'Rule=Door count', f'Count={j}', 'Changed')][j % 4]
                            it = lambda l, v: f'<tt:{l}>' + ''.join('<tt:SimpleItem Name="%s" Value="%s"/>' % tuple(x.split('=')) for x in v.split(';')) + f'</tt:{l}>'
                            t = datetime.datetime.utcnow().isoformat() + 'Z'
                            m = (f'<?xml version="1.0" encoding="UTF-8"?><tt:MetadataStream xmlns:tt="http://www.onvif.org/ver10/schema" xmlns:wsnt="http://docs.oasis-open.org/wsn/b-2" xmlns:tns1="http://www.onvif.org/ver10/topics"><tt:Event><wsnt:NotificationMessage>'
                                 f'<wsnt:Topic Dialect="http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet">tns1:{topic}</wsnt:Topic><wsnt:Message><tt:Message UtcTime="{t}" PropertyOperation="{op}">{it("Source", src)}{it("Data", data)}</tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>').encode()
                            send(1, [m[:200], m[200:400], m[400:]], i * 9000 + 1, True)
                        i += 1
                except OSError: pass
            try:
                while True:
                    c = s.rfile.read(1)
                    if not c: break
                    if c == b'$': _, l = struct.unpack('>BH', s.rfile.read(3)); s.rfile.read(l); continue
                    q = c + b''.join(iter(s.rfile.readline, b'\r\n')); q = q.decode()
                    op, uri = q.split()[:2]; cseq = re.search(r'(?im)^CSeq:\s*(\d+)', q)[1]
                    a = dict(re.findall(r'(\w+)="([^"]*)"', (re.search(r'(?im)^Authorization:(.*)', q) or ['', ''])[1])); md = lambda v: hashlib.md5(v.encode()).hexdigest()
                    ok = a.get('username') == user and a.get('response') == md(md(f'{user}:cam:{pw}') + ':abc:' + md(f'{op}:{a.get("uri")}'))
                    log.write(f'RTSP {op} user={a.get("username", "-")} {"ok" if ok else "open" if op == "OPTIONS" else "REFUSED"}\n')
                    head, body, code = '', '', '200 OK'
                    if op == 'OPTIONS': head = 'Public: OPTIONS, DESCRIBE, SETUP, PLAY, TEARDOWN\r\n'
                    elif not ok: code, head = '401 Unauthorized', 'WWW-Authenticate: Digest realm="cam", nonce="abc"\r\n'
                    elif op == 'DESCRIBE': body = sdp; head = f'Content-Base: {uri}/\r\nContent-Type: application/sdp\r\n'
                    elif op == 'SETUP':
                        t = re.search(r'interleaved=(\d+)', q)
                        if t: chan[int(uri[-1])] = int(t[1]); head = f'Session: 1;timeout=60\r\nTransport: RTP/AVP/TCP;unicast;interleaved={t[1]}-{int(t[1]) + 1}\r\n'
                        else: code = '461 Unsupported Transport'
                    else: head = 'Session: 1\r\n'
                    with lock: s.request.sendall(f'RTSP/1.0 {code}\r\nCSeq: {cseq}\r\n{head}Content-Length: {len(body)}\r\n\r\n{body}'.encode())
                    if op == 'PLAY' and ok: threading.Thread(target=play, daemon=True).start()
                    if op == 'TEARDOWN': break
            except OSError: pass
            stop.set()
    socketserver.ThreadingTCPServer.allow_reuse_address = True
    srv = socketserver.ThreadingTCPServer(('0.0.0.0', port), H); srv.daemon_threads = True
    threading.Thread(target=srv.serve_forever, daemon=True).start()
