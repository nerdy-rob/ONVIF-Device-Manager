"""Simulated ONVIF device: accepts one user, logs which user each request signed in as."""
import re, sys, base64, hashlib, socket, threading, datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
name, port, user, pw, host = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4], sys.argv[5]
codec, discover = sys.argv[6], len(sys.argv) > 7
log = open(f'{name}.log', 'w', buffering=1)
TDS = 'http://www.onvif.org/ver10/device/wsdl'
URL = f'http://{host}:{port}/onvif/device_service'
import fakertsp
fakertsp.serve(host, port + 1000, user, pw, codec, log)
TRT = 'http://www.onvif.org/ver10/media/wsdl'
MC = '<tt:Multicast><tt:Address><tt:Type>IPv4</tt:Type><tt:IPv4Address>0.0.0.0</tt:IPv4Address></tt:Address><tt:Port>0</tt:Port><tt:TTL>0</tt:TTL><tt:AutoStart>false</tt:AutoStart></tt:Multicast><tt:SessionTimeout>PT60S</tt:SessionTimeout>'
PROFILE = ('<tt:Name>Main</tt:Name><tt:VideoSourceConfiguration token="vsc"><tt:Name>vsc</tt:Name><tt:UseCount>1</tt:UseCount><tt:SourceToken>vs</tt:SourceToken><tt:Bounds x="0" y="0" width="640" height="480"/></tt:VideoSourceConfiguration>'
           '<tt:VideoEncoderConfiguration token="vec"><tt:Name>vec</tt:Name><tt:UseCount>1</tt:UseCount><tt:Encoding>H264</tt:Encoding><tt:Resolution><tt:Width>640</tt:Width><tt:Height>480</tt:Height></tt:Resolution><tt:Quality>1</tt:Quality>'
           f'<tt:RateControl><tt:FrameRateLimit>10</tt:FrameRateLimit><tt:EncodingInterval>1</tt:EncodingInterval><tt:BitrateLimit>512</tt:BitrateLimit></tt:RateControl>{MC}</tt:VideoEncoderConfiguration>'
           f'<tt:MetadataConfiguration token="mc"><tt:Name>mc</tt:Name><tt:UseCount>1</tt:UseCount><tt:Analytics>true</tt:Analytics>{MC}</tt:MetadataConfiguration>')
def field(q, n):
    m = re.search(rf'<(?:\w+:)?{n}\b[^>]*>([^<]*)<', q)
    return m[1] if m else None
class H(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    def log_message(s, *a): pass
    def env(s, body, code=200):
        b = ('<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" '
             f'xmlns:tds="{TDS}" xmlns:trt="{TRT}" xmlns:tt="http://www.onvif.org/ver10/schema" xmlns:ter="http://www.onvif.org/ver10/error"><s:Body>{body}</s:Body></s:Envelope>').encode()
        s.send_response(code); s.send_header('Content-Type', 'application/soap+xml; charset=utf-8')
        s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_GET(s):
        b = open(re.sub(r'[^/\\]*$', '', __file__) + 'snap.jpg', 'rb').read()
        s.send_response(200); s.send_header('Content-Type', 'image/jpeg'); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_POST(s):
        q = s.rfile.read(int(s.headers.get('Content-Length', 0))).decode()
        m = re.search(r'<(?:\w+:)?Body[^>]*>\s*<(?:\w+:)?(\w+)', q)
        op, who, ok = (m[1] if m else '?'), field(q, 'Username'), False
        if who == user:
            d = hashlib.sha1(base64.b64decode(field(q, 'Nonce')) + field(q, 'Created').encode() + pw.encode()).digest()
            ok = base64.b64encode(d).decode() == field(q, 'Password')
        log.write(f'{op} user={who or "-"} {"ok" if ok else "open" if op == "GetSystemDateAndTime" else "REFUSED"}\n')
        if op == 'GetSystemDateAndTime':
            n = datetime.datetime.utcnow()
            return s.env(f'<tds:GetSystemDateAndTimeResponse><tds:SystemDateAndTime><tt:DateTimeType>NTP</tt:DateTimeType><tt:DaylightSavings>false</tt:DaylightSavings><tt:UTCDateTime><tt:Time><tt:Hour>{n.hour}</tt:Hour><tt:Minute>{n.minute}</tt:Minute><tt:Second>{n.second}</tt:Second></tt:Time><tt:Date><tt:Year>{n.year}</tt:Year><tt:Month>{n.month}</tt:Month><tt:Day>{n.day}</tt:Day></tt:Date></tt:UTCDateTime></tds:SystemDateAndTime></tds:GetSystemDateAndTimeResponse>')
        if not ok:
            return s.env('<s:Fault><s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value>ter:NotAuthorized</s:Value></s:Subcode></s:Code><s:Reason><s:Text xml:lang="en">Sender not authorized</s:Text></s:Reason></s:Fault>', 400)
        body = {
            'GetDeviceInformation': f'<tds:Manufacturer>Simulated</tds:Manufacturer><tds:Model>{name}</tds:Model><tds:FirmwareVersion>1.0</tds:FirmwareVersion><tds:SerialNumber>1</tds:SerialNumber><tds:HardwareId>1</tds:HardwareId>',
            'GetScopes': ''.join(f'<tds:Scopes><tt:ScopeDef>Configurable</tt:ScopeDef><tt:ScopeItem>onvif://www.onvif.org/{x}</tt:ScopeItem></tds:Scopes>' for x in (f'name/{name}', 'location/Test')),
            'GetCapabilities': f'<tds:Capabilities><tt:Device><tt:XAddr>{URL}</tt:XAddr></tt:Device><tt:Media><tt:XAddr>{URL}</tt:XAddr><tt:StreamingCapabilities><tt:RTPMulticast>false</tt:RTPMulticast><tt:RTP_TCP>true</tt:RTP_TCP><tt:RTP_RTSP_TCP>true</tt:RTP_RTSP_TCP></tt:StreamingCapabilities></tt:Media></tds:Capabilities>',
            'GetVideoSources': '<trt:VideoSources token="vs"><tt:Framerate>10</tt:Framerate><tt:Resolution><tt:Width>640</tt:Width><tt:Height>480</tt:Height></tt:Resolution></trt:VideoSources>',
            'GetProfiles': f'<trt:Profiles token="p" fixed="true">{PROFILE}</trt:Profiles>',
            'GetProfile': f'<trt:Profile token="p" fixed="true">{PROFILE}</trt:Profile>',
            'GetMetadataConfiguration': f'<trt:Configuration token="mc"><tt:Name>mc</tt:Name><tt:UseCount>1</tt:UseCount><tt:Analytics>true</tt:Analytics>{MC}</trt:Configuration>',
            'GetSnapshotUri': f'<trt:MediaUri><tt:Uri>http://{host}:{port}/snap.jpg</tt:Uri><tt:InvalidAfterConnect>false</tt:InvalidAfterConnect><tt:InvalidAfterReboot>false</tt:InvalidAfterReboot><tt:Timeout>PT0S</tt:Timeout></trt:MediaUri>' if name != 'CamFound' else '',
            'GetStreamUri': f'<trt:MediaUri><tt:Uri>rtsp://{host}:{port + 1000}/live</tt:Uri><tt:InvalidAfterConnect>false</tt:InvalidAfterConnect><tt:InvalidAfterReboot>false</tt:InvalidAfterReboot><tt:Timeout>PT0S</tt:Timeout></trt:MediaUri>',
        }.get(op, '')
        x = 'trt' if TRT in q else 'tds'
        s.env(f'<{x}:{op}Response>{body}</{x}:{op}Response>')
def discovery():
    k = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); k.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    k.bind(('', 3702))
    k.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton('239.255.255.250') + socket.inet_aton(host))
    i = 0
    while True:
        d, a = k.recvfrom(65535); q = d.decode(errors='replace')
        if 'Probe>' not in q or 'ProbeMatch' in q: continue
        i += 1; mid = field(q, 'MessageID'); log.write('PROBE\n')
        k.sendto(f'''<?xml version="1.0" encoding="utf-8"?><e:Envelope xmlns:e="http://www.w3.org/2003/05/soap-envelope" xmlns:w="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:dn="http://www.onvif.org/ver10/network/wsdl"><e:Header><w:MessageID>uuid:00000000-0000-0000-0000-{i:012d}</w:MessageID><w:RelatesTo>{mid}</w:RelatesTo><w:To>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</w:To><w:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/ProbeMatches</w:Action><d:AppSequence InstanceId="1" MessageNumber="{i}"/></e:Header><e:Body><d:ProbeMatches><d:ProbeMatch><w:EndpointReference><w:Address>urn:uuid:11111111-2222-3333-4444-{port:012d}</w:Address></w:EndpointReference><d:Types>dn:NetworkVideoTransmitter</d:Types><d:Scopes>onvif://www.onvif.org/name/{name} onvif://www.onvif.org/location/Test</d:Scopes><d:XAddrs>{URL}</d:XAddrs><d:MetadataVersion>1</d:MetadataVersion></d:ProbeMatch></d:ProbeMatches></e:Body></e:Envelope>'''.encode(), a)
if discover: threading.Thread(target=discovery, daemon=True).start()
ThreadingHTTPServer(('0.0.0.0', port), H).serve_forever()
