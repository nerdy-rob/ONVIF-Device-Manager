"""Simulated ONVIF device: accepts one user, logs which user each request signed in as."""
import re, sys, time, base64, hashlib, socket, threading, datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
name, port, user, pw, host = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4], sys.argv[5]
codec, discover = sys.argv[6], len(sys.argv) > 7
T0 = time.time()
times = open(f'{name}-times.log', 'w', buffering=1)
log = open(f'{name}.log', 'w', buffering=1)
TDS = 'http://www.onvif.org/ver10/device/wsdl'
URL = f'http://{host}:{port}/onvif/device_service'
import fakertsp
fakertsp.serve(host, port + 1000, user, pw, codec, log)
SP, PTZ = 'http://www.onvif.org/ver10/tptz/', 'http://www.onvif.org/ver20/ptz/wsdl'
presets, moves = {'1': 'Driveway', '2': 'Front gate', '3': ''}, threading.Lock()
TIM = 'http://www.onvif.org/ver20/imaging/wsdl'
TRT = 'http://www.onvif.org/ver10/media/wsdl'
MC = '<tt:Multicast><tt:Address><tt:Type>IPv4</tt:Type><tt:IPv4Address>0.0.0.0</tt:IPv4Address></tt:Address><tt:Port>0</tt:Port><tt:TTL>0</tt:TTL><tt:AutoStart>false</tt:AutoStart></tt:Multicast><tt:SessionTimeout>PT60S</tt:SessionTimeout>'
TAN = 'http://www.onvif.org/ver20/analytics/wsdl'
PROFILE = ('<tt:Name>Main</tt:Name><tt:VideoSourceConfiguration token="vsc"><tt:Name>vsc</tt:Name><tt:UseCount>1</tt:UseCount><tt:SourceToken>vs</tt:SourceToken><tt:Bounds x="0" y="0" width="640" height="480"/></tt:VideoSourceConfiguration>'
           '<tt:VideoEncoderConfiguration token="vec"><tt:Name>vec</tt:Name><tt:UseCount>1</tt:UseCount><tt:Encoding>H264</tt:Encoding><tt:Resolution><tt:Width>640</tt:Width><tt:Height>480</tt:Height></tt:Resolution><tt:Quality>1</tt:Quality>'
           f'<tt:RateControl><tt:FrameRateLimit>10</tt:FrameRateLimit><tt:EncodingInterval>1</tt:EncodingInterval><tt:BitrateLimit>512</tt:BitrateLimit></tt:RateControl><tt:H264><tt:GovLength>20</tt:GovLength><tt:H264Profile>Main</tt:H264Profile></tt:H264>{MC}</tt:VideoEncoderConfiguration>'
           '<tt:VideoAnalyticsConfiguration token="vac"><tt:Name>vac</tt:Name><tt:UseCount>1</tt:UseCount><tt:AnalyticsEngineConfiguration/><tt:RuleEngineConfiguration/></tt:VideoAnalyticsConfiguration>'
           '<tt:PTZConfiguration token="ptz"><tt:Name>ptz</tt:Name><tt:UseCount>1</tt:UseCount><tt:NodeToken>node</tt:NodeToken>'
           f'<tt:DefaultAbsolutePantTiltPositionSpace>{SP}PanTiltSpaces/PositionGenericSpace</tt:DefaultAbsolutePantTiltPositionSpace><tt:DefaultAbsoluteZoomPositionSpace>{SP}ZoomSpaces/PositionGenericSpace</tt:DefaultAbsoluteZoomPositionSpace>'
           f'<tt:DefaultRelativePanTiltTranslationSpace>{SP}PanTiltSpaces/TranslationGenericSpace</tt:DefaultRelativePanTiltTranslationSpace><tt:DefaultContinuousPanTiltVelocitySpace>{SP}PanTiltSpaces/VelocityGenericSpace</tt:DefaultContinuousPanTiltVelocitySpace>'
           f'<tt:DefaultPTZSpeed><tt:PanTilt x="0.5" y="0.5" space="{SP}PanTiltSpaces/GenericSpeedSpace"/></tt:DefaultPTZSpeed><tt:DefaultPTZTimeout>PT10S</tt:DefaultPTZTimeout></tt:PTZConfiguration>'
           f'<tt:MetadataConfiguration token="mc"><tt:Name>mc</tt:Name><tt:UseCount>1</tt:UseCount><tt:Analytics>true</tt:Analytics>{MC}</tt:MetadataConfiguration>')
TEV, WSNT, WSA = 'http://www.onvif.org/ver10/events/wsdl', 'http://docs.oasis-open.org/wsn/b-2', 'http://www.w3.org/2005/08/addressing'
subs, refused = {}, []
active, turn = 0, threading.Lock()
# listed first, like a Dahua that has a profile without a video stream
NO_VIDEO = PROFILE[:PROFILE.index('</tt:VideoSourceConfiguration>')].replace('>Main<', '>No video<', 1) + '</tt:VideoSourceConfiguration>'

def note(topic, source, data, op='Changed'):
    items = lambda l, d: f'<tt:{l}>' + ''.join(f'<tt:SimpleItem Name="{k}" Value="{v}"/>' for k, v in d.items()) + f'</tt:{l}>'
    n = datetime.datetime.utcnow().strftime('%Y-%m-%dT%H:%M:%SZ')
    return topic, (f'<wsnt:NotificationMessage><wsnt:Topic Dialect="http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet">{topic}</wsnt:Topic><wsnt:Message>'
                   f'<tt:Message UtcTime="{n}" PropertyOperation="{op}">{items("Source", source)}{items("Data", data)}</tt:Message></wsnt:Message></wsnt:NotificationMessage>')
def notes(i):
    """what the camera reports in step i of a subscription; step 0 is how things are"""
    field, line, motion = 'tns1:RuleEngine/FieldDetector/ObjectsInside', 'tns1:RuleEngine/LineDetector/Crossed', 'tns1:VideoSource/MotionAlarm'
    if i == 0: return [note(motion, {'Source': 'vs'}, {'State': 'false'}, 'Initialized'), note(field, {'VideoSource': 'vs', 'Rule': 'Driveway'}, {'IsInside': 'true', 'ObjectId': '7'}, 'Initialized')]
    if i % 3 == 0: return [note(line, {'VideoSource': 'vs', 'Rule': 'Front gate'}, {'ObjectId': str(10 + i)})]
    return [note(motion, {'Source': 'vs'}, {'State': 'true' if i % 3 == 1 else 'false'})]
def events(s, op, q):
    """body of the answer to an event request, or None"""
    now = datetime.datetime.utcnow(); t = lambda d: (now + datetime.timedelta(seconds=d)).strftime('%Y-%m-%dT%H:%M:%SZ')
    if op == 'GetEventProperties':
        topic = lambda *names: ''.join(f'<{n}>' for n in names[:-1]) + f'<{names[-1]} wstop:topic="true"/>' + ''.join(f'</{n}>' for n in reversed(names[:-1]))
        return (f'<tev:GetEventPropertiesResponse><tev:TopicNamespaceLocation>http://www.onvif.org/onvif/ver10/topics/topicns.xml</tev:TopicNamespaceLocation><wsnt:FixedTopicSet>true</wsnt:FixedTopicSet>'
                f'<wstop:TopicSet xmlns:wstop="http://docs.oasis-open.org/wsn/t-1" xmlns:tns1="http://www.onvif.org/ver10/topics">{topic("tns1:VideoSource", "MotionAlarm")}{topic("tns1:RuleEngine", "LineDetector", "Crossed")}</wstop:TopicSet>'
                '<wsnt:TopicExpressionDialect>http://docs.oasis-open.org/wsn/t-1/TopicExpression/Concrete</wsnt:TopicExpressionDialect><wsnt:TopicExpressionDialect>http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet</wsnt:TopicExpressionDialect>'
                '<tev:MessageContentFilterDialect>http://www.onvif.org/ver10/tev/messageContentFilter/ItemFilter</tev:MessageContentFilterDialect><tev:MessageContentSchemaLocation>http://www.onvif.org/onvif/ver10/schema/onvif.xsd</tev:MessageContentSchemaLocation></tev:GetEventPropertiesResponse>')
    if op == 'CreatePullPointSubscription':
        i = len(subs) + 1; subs[i] = [0, field(q, 'TopicExpression')]; log.write(f'SUBSCRIBED filter={subs[i][1]}\n')
        return f'<tev:CreatePullPointSubscriptionResponse><tev:SubscriptionReference><wsa:Address>http://{host}:{port}/onvif/subscription/{i}</wsa:Address></tev:SubscriptionReference><wsnt:CurrentTime>{t(0)}</wsnt:CurrentTime><wsnt:TerminationTime>{t(600)}</wsnt:TerminationTime></tev:CreatePullPointSubscriptionResponse>'
    if op == 'PullMessages':
        sub = subs[int(s.path.split('/')[-1])]; found = []
        while not found:
            if sub[0]: time.sleep(2)
            found = [x for topic, x in notes(sub[0]) if not sub[1] or sub[1].strip() == topic]; sub[0] += 1
        return f'<tev:PullMessagesResponse><tev:CurrentTime>{t(0)}</tev:CurrentTime><tev:TerminationTime>{t(600)}</tev:TerminationTime>{"".join(found)}</tev:PullMessagesResponse>'
    if op == 'Renew': return f'<wsnt:RenewResponse><wsnt:TerminationTime>{t(60)}</wsnt:TerminationTime><wsnt:CurrentTime>{t(0)}</wsnt:CurrentTime></wsnt:RenewResponse>'
    if op == 'Unsubscribe': return '<wsnt:UnsubscribeResponse/>'
def field(q, n):
    m = re.search(rf'<(?:\w+:)?{n}\b[^>]*>([^<]*)<', q)
    return m[1] if m else None
class H(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    def log_message(s, *a): pass
    def env(s, body, code=200, head=""):
        b = ('<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" '
             f'xmlns:tds="{TDS}" xmlns:trt="{TRT}" xmlns:tptz="{PTZ}" xmlns:timg="{TIM}" xmlns:tan="{TAN}" xmlns:tt="http://www.onvif.org/ver10/schema" xmlns:ter="http://www.onvif.org/ver10/error" xmlns:tev="{TEV}" xmlns:wsnt="{WSNT}" xmlns:wsa="{WSA}">{head}<s:Body>{body}</s:Body></s:Envelope>').encode()
        s.send_response(code); s.send_header('Content-Type', 'application/soap+xml; charset=utf-8')
        s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_GET(s):
        if s.path == '/rules.xsd':
            b = (b'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:simulated"><xs:simpleType name="Direction"><xs:restriction base="xs:string"><xs:enumeration value="Left"/><xs:enumeration value="Right"/><xs:enumeration value="Any"/></xs:restriction></xs:simpleType>'
                 b'<xs:simpleType name="Level"><xs:restriction base="xs:int"><xs:minInclusive value="0"/><xs:maxInclusive value="100"/></xs:restriction></xs:simpleType></xs:schema>')
            s.send_response(200); s.send_header('Content-Type', 'application/xml'); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b); return
        if s.path != '/snap.jpg':
            # a web page the way cameras do it: the root sends you on, and the page needs a current browser
            log.write(f'GET {s.path} {"Edg" if "Edg/" in s.headers.get("User-Agent", "") else "other"}\n')
            b = b'<!DOCTYPE html><title>Simulated</title><body style="font-family:sans-serif"><h1>Simulated camera</h1><p id=p>script did not run</p><script>const f = (...a) => a?.[0] ?? "none"; p.textContent = `Script ran: ${f("yes")}`; fetch("/script-ran")</script>' if s.path == '/login.htm' else b''
            s.send_response(302 if s.path == '/' else 200 if b or s.path == '/script-ran' else 404)
            if s.path == '/': s.send_header('Location', '/login.htm')
            s.send_header('Content-Type', 'text/html'); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b); return
        b = open(re.sub(r'[^/\\]*$', '', __file__) + 'snap.jpg', 'rb').read()
        s.send_response(200); s.send_header('Content-Type', 'image/jpeg'); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_POST(s):
        # a small camera: it is too busy for two requests at once (not counting the one that waits for events)
        global active
        if name != 'CamShared' or '/subscription/' in s.path: return s.answer()
        with turn: active += 1; busy = active > 1
        try:
            if busy:
                s.rfile.read(int(s.headers.get('Content-Length', 0))); log.write('TOO BUSY\n')
                s.send_response(503); s.send_header('Content-Length', '0'); s.end_headers(); return
            time.sleep(0.2); s.answer()
        finally:
            with turn: active -= 1
    def answer(s):
        q = s.rfile.read(int(s.headers.get('Content-Length', 0))).decode()
        m = re.search(r'<(?:\w+:)?Body[^>]*>\s*<(?:\w+:)?(\w+)', q)
        six = s.client_address[0] == '::1'
        times.write(f'{time.time() - T0:.1f} {"IPv6" if six else "IPv4"} {m[1] if m else "?"} {field(q, "Username")}\n')
        if six: log.write('IPV6 request\n')
        op, who, ok = (m[1] if m else '?'), field(q, 'Username'), False
        if who == user:
            d = hashlib.sha1(base64.b64decode(field(q, 'Nonce')) + field(q, 'Created').encode() + pw.encode()).digest()
            ok = base64.b64encode(d).decode() == field(q, 'Password')
            # a strict camera: only the usual form of the token
            if name == 'CamShared': ok = ok and len(base64.b64decode(field(q, 'Nonce'))) == 16 and '.' not in field(q, 'Created')
        log.write(f'{op} user={who or "-"} {"ok" if ok else "open" if op == "GetSystemDateAndTime" else "REFUSED"}\n')
        if op == 'GetSystemDateAndTime':
            n = datetime.datetime.utcnow() + datetime.timedelta(seconds=200 if name == 'CamFound' else 0)
            return s.env(f'<tds:GetSystemDateAndTimeResponse><tds:SystemDateAndTime><tt:DateTimeType>NTP</tt:DateTimeType><tt:DaylightSavings>true</tt:DaylightSavings><tt:TimeZone><tt:TZ>AEST-10AEDT,M10.1.0,M4.1.0/3</tt:TZ></tt:TimeZone><tt:UTCDateTime><tt:Time><tt:Hour>{n.hour}</tt:Hour><tt:Minute>{n.minute}</tt:Minute><tt:Second>{n.second}</tt:Second></tt:Time><tt:Date><tt:Year>{n.year}</tt:Year><tt:Month>{n.month}</tt:Month><tt:Day>{n.day}</tt:Day></tt:Date></tt:UTCDateTime></tds:SystemDateAndTime></tds:GetSystemDateAndTimeResponse>')
        if not ok:
            return s.env('<s:Fault><s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value>ter:NotAuthorized</s:Value></s:Subcode></s:Code><s:Reason><s:Text xml:lang="en">Sender not authorized</s:Text></s:Reason></s:Fault>', 400)
        action, mid = field(q, 'Action'), field(q, 'MessageID')
        head = lambda a: f'<s:Header><wsa:Action>{a}</wsa:Action>' + (f'<wsa:RelatesTo>{mid}</wsa:RelatesTo>' if mid else '') + '</s:Header>' if action else ''
        if op == 'CreatePullPointSubscription' and name == 'CamShared' and not refused:
            refused.append(1)
            return s.env('<s:Fault><s:Code><s:Value>s:Receiver</s:Value></s:Code><s:Reason><s:Text xml:lang="en">Too many subscriptions</s:Text></s:Reason></s:Fault>', 500, head(WSA + '/soap/fault'))
        ev = events(s, op, q)
        if ev: return s.env(ev, 200, head(re.sub('Request$', 'Response', action or '')))
        if op == 'SetPreset': presets['4'] = field(q, 'PresetName')
        if op in ('ContinuousMove', 'Stop', 'RelativeMove', 'AbsoluteMove', 'GotoPreset'):
            # a slow move: a stop that doesn't wait for it would come first and be lost
            if op == 'ContinuousMove': time.sleep(1.5)
            what = ' '.join(re.findall(r'<(?:\w+:)?(?:PanTilt|Zoom|PresetToken)\b[^>]*>[^<]*', re.sub(r' xmlns(:\w+)?="[^"]*"', '', q)))
            log.write(f'PTZ {op} {what}\n')
        body = {
            'GetDeviceInformation': f'<tds:Manufacturer>Simulated</tds:Manufacturer><tds:Model>{name}</tds:Model><tds:FirmwareVersion>1.0</tds:FirmwareVersion><tds:SerialNumber>1</tds:SerialNumber><tds:HardwareId>1</tds:HardwareId>',
            'GetScopes': ''.join(f'<tds:Scopes><tt:ScopeDef>Configurable</tt:ScopeDef><tt:ScopeItem>onvif://www.onvif.org/{x}</tt:ScopeItem></tds:Scopes>' for x in (f'name/{name}', 'location/Test')),
            'GetCapabilities': f'<tds:Capabilities><tt:Analytics><tt:XAddr>{URL}</tt:XAddr><tt:RuleSupport>true</tt:RuleSupport><tt:AnalyticsModuleSupport>true</tt:AnalyticsModuleSupport></tt:Analytics><tt:Device><tt:XAddr>{URL}</tt:XAddr><tt:Network><tt:IPFilter>false</tt:IPFilter><tt:ZeroConfiguration>true</tt:ZeroConfiguration><tt:IPVersion6>false</tt:IPVersion6><tt:DynDNS>false</tt:DynDNS></tt:Network><tt:System><tt:DiscoveryResolve>true</tt:DiscoveryResolve><tt:DiscoveryBye>true</tt:DiscoveryBye><tt:RemoteDiscovery>false</tt:RemoteDiscovery><tt:SystemBackup>true</tt:SystemBackup><tt:SystemLogging>true</tt:SystemLogging><tt:FirmwareUpgrade>true</tt:FirmwareUpgrade><tt:SupportedVersions><tt:Major>2</tt:Major><tt:Minor>60</tt:Minor></tt:SupportedVersions></tt:System></tt:Device><tt:Events><tt:XAddr>{URL}</tt:XAddr><tt:WSSubscriptionPolicySupport>false</tt:WSSubscriptionPolicySupport><tt:WSPullPointSupport>{"false" if discover else "true"}</tt:WSPullPointSupport><tt:WSPausableSubscriptionManagerInterfaceSupport>false</tt:WSPausableSubscriptionManagerInterfaceSupport></tt:Events><tt:Imaging><tt:XAddr>{URL}</tt:XAddr></tt:Imaging><tt:Media><tt:XAddr>{URL.replace(host, "169.254.5.1") if discover else URL}</tt:XAddr><tt:StreamingCapabilities><tt:RTPMulticast>false</tt:RTPMulticast><tt:RTP_TCP>true</tt:RTP_TCP><tt:RTP_RTSP_TCP>true</tt:RTP_RTSP_TCP></tt:StreamingCapabilities></tt:Media><tt:PTZ><tt:XAddr>{URL}</tt:XAddr></tt:PTZ></tds:Capabilities>',
            'GetVideoSources': '<trt:VideoSources token="vs"><tt:Framerate>10</tt:Framerate><tt:Resolution><tt:Width>640</tt:Width><tt:Height>480</tt:Height></tt:Resolution></trt:VideoSources>',
            'GetProfiles': f'<trt:Profiles token="novideo" fixed="false">{NO_VIDEO}</trt:Profiles><trt:Profiles token="p" fixed="true">{PROFILE}</trt:Profiles>',
            'GetProfile': f'<trt:Profile token="p" fixed="true">{PROFILE}</trt:Profile>',
            'GetMetadataConfiguration': f'<trt:Configuration token="mc"><tt:Name>mc</tt:Name><tt:UseCount>1</tt:UseCount><tt:Analytics>true</tt:Analytics>{MC}</trt:Configuration>',
            'GetSnapshotUri': f'<trt:MediaUri><tt:Uri>http://{host}:{port}/snap.jpg</tt:Uri><tt:InvalidAfterConnect>false</tt:InvalidAfterConnect><tt:InvalidAfterReboot>false</tt:InvalidAfterReboot><tt:Timeout>PT0S</tt:Timeout></trt:MediaUri>' if name != 'CamFound' else '',
            'GetStreamUri': f'<trt:MediaUri><tt:Uri>rtsp://{host}:{port + 1000}/live</tt:Uri><tt:InvalidAfterConnect>false</tt:InvalidAfterConnect><tt:InvalidAfterReboot>false</tt:InvalidAfterReboot><tt:Timeout>PT0S</tt:Timeout></trt:MediaUri>',
            'GetNetworkInterfaces': f'<tds:NetworkInterfaces token="eth0"><tt:Enabled>true</tt:Enabled><tt:Info><tt:Name>eth0</tt:Name><tt:HwAddress>00:11:22:33:44:55</tt:HwAddress><tt:MTU>1500</tt:MTU></tt:Info><tt:IPv4><tt:Enabled>true</tt:Enabled><tt:Config><tt:Manual><tt:Address>{host}</tt:Address><tt:PrefixLength>24</tt:PrefixLength></tt:Manual><tt:DHCP>false</tt:DHCP></tt:Config></tt:IPv4></tds:NetworkInterfaces>' + ('<tds:NetworkInterfaces token="eth1"><tt:Enabled>true</tt:Enabled></tds:NetworkInterfaces>' if discover else ''),
            'GetNTP': f'<tds:NTPInformation><tt:FromDHCP>false</tt:FromDHCP><tt:NTPManual><tt:Type>DNS</tt:Type><tt:DNSname>pool.ntp.org</tt:DNSname></tt:NTPManual></tds:NTPInformation>',
            'GetHostname': f'<tds:HostnameInformation><tt:FromDHCP>false</tt:FromDHCP><tt:Name>simulated-cam</tt:Name></tds:HostnameInformation>',
            'GetNetworkDefaultGateway': f'<tds:NetworkGateway><tt:IPv4Address>192.0.2.1</tt:IPv4Address></tds:NetworkGateway>',
            'GetDNS': f'<tds:DNSInformation><tt:FromDHCP>false</tt:FromDHCP><tt:DNSManual><tt:Type>IPv4</tt:Type><tt:IPv4Address>192.0.2.53</tt:IPv4Address></tt:DNSManual></tds:DNSInformation>' if not discover else '<tds:DNSInformation><tt:FromDHCP>true</tt:FromDHCP><tt:DNSFromDHCP><tt:Type>IPv4</tt:Type></tt:DNSFromDHCP></tds:DNSInformation>',
            'GetNetworkProtocols': f'<tds:NetworkProtocols><tt:Name>HTTP</tt:Name><tt:Enabled>true</tt:Enabled><tt:Port>80</tt:Port></tds:NetworkProtocols><tds:NetworkProtocols><tt:Name>HTTPS</tt:Name><tt:Enabled>false</tt:Enabled><tt:Port>443</tt:Port></tds:NetworkProtocols><tds:NetworkProtocols><tt:Name>RTSP</tt:Name><tt:Enabled>true</tt:Enabled><tt:Port>554</tt:Port></tds:NetworkProtocols>',
            'GetZeroConfiguration': f'<tds:ZeroConfiguration><tt:InterfaceToken>eth0</tt:InterfaceToken><tt:Enabled>true</tt:Enabled><tt:Addresses>169.254.10.20</tt:Addresses></tds:ZeroConfiguration>',
            'GetDiscoveryMode': f'<tds:DiscoveryMode>Discoverable</tds:DiscoveryMode>',
            'GetSystemLog': '<tds:SystemLog><tt:String>simulated log line</tt:String></tds:SystemLog>',
            'GetUsers': f'<tds:User><tt:Username>admin</tt:Username><tt:UserLevel>Administrator</tt:UserLevel></tds:User><tds:User><tt:Username>operator</tt:Username><tt:UserLevel>Operator</tt:UserLevel></tds:User><tds:User><tt:Username>viewer</tt:Username><tt:UserLevel>User</tt:UserLevel></tds:User>',
            'GetVideoEncoderConfigurationOptions': f'<trt:Options><tt:QualityRange><tt:Min>1</tt:Min><tt:Max>5</tt:Max></tt:QualityRange><tt:H264><tt:ResolutionsAvailable><tt:Width>640</tt:Width><tt:Height>480</tt:Height></tt:ResolutionsAvailable><tt:ResolutionsAvailable><tt:Width>1280</tt:Width><tt:Height>720</tt:Height></tt:ResolutionsAvailable><tt:GovLengthRange><tt:Min>1</tt:Min><tt:Max>100</tt:Max></tt:GovLengthRange><tt:FrameRateRange><tt:Min>1</tt:Min><tt:Max>30</tt:Max></tt:FrameRateRange><tt:EncodingIntervalRange><tt:Min>1</tt:Min><tt:Max>5</tt:Max></tt:EncodingIntervalRange><tt:H264ProfilesSupported>Main</tt:H264ProfilesSupported></tt:H264></trt:Options>',
            'GetImagingSettings': f'<timg:ImagingSettings><tt:Brightness>50</tt:Brightness><tt:ColorSaturation>40</tt:ColorSaturation><tt:Contrast>60</tt:Contrast><tt:Focus><tt:AutoFocusMode>AUTO</tt:AutoFocusMode></tt:Focus><tt:Sharpness>30</tt:Sharpness><tt:WhiteBalance><tt:Mode>AUTO</tt:Mode></tt:WhiteBalance></timg:ImagingSettings>',
            'GetOptions': f'<timg:ImagingOptions><tt:Brightness><tt:Min>0</tt:Min><tt:Max>100</tt:Max></tt:Brightness><tt:ColorSaturation><tt:Min>0</tt:Min><tt:Max>100</tt:Max></tt:ColorSaturation><tt:Contrast><tt:Min>0</tt:Min><tt:Max>100</tt:Max></tt:Contrast><tt:Focus><tt:AutoFocusModes>AUTO</tt:AutoFocusModes><tt:AutoFocusModes>MANUAL</tt:AutoFocusModes></tt:Focus><tt:Sharpness><tt:Min>0</tt:Min><tt:Max>100</tt:Max></tt:Sharpness><tt:WhiteBalance><tt:Mode>AUTO</tt:Mode><tt:Mode>MANUAL</tt:Mode></tt:WhiteBalance></timg:ImagingOptions>',
            'GetNode': f'<tptz:PTZNode token="node"><tt:Name>node</tt:Name><tt:SupportedPTZSpaces>' + ''.join(f'<tt:{t}><tt:URI>{SP}{u}</tt:URI>' + ''.join(f'<tt:{a}Range><tt:Min>{lo}</tt:Min><tt:Max>1</tt:Max></tt:{a}Range>' for a in ax) + f'</tt:{t}>' for t, u, ax, lo in (
                ('AbsolutePanTiltPositionSpace', 'PanTiltSpaces/PositionGenericSpace', 'XY', -1), ('AbsoluteZoomPositionSpace', 'ZoomSpaces/PositionGenericSpace', 'X', 0), ('RelativePanTiltTranslationSpace', 'PanTiltSpaces/TranslationGenericSpace', 'XY', -1),
                ('ContinuousPanTiltVelocitySpace', 'PanTiltSpaces/VelocityGenericSpace', 'XY', -1), ('ContinuousZoomVelocitySpace', 'ZoomSpaces/VelocityGenericSpace', 'X', -1), ('PanTiltSpeedSpace', 'PanTiltSpaces/GenericSpeedSpace', 'X', 0))) + '</tt:SupportedPTZSpaces><tt:MaximumNumberOfPresets>9</tt:MaximumNumberOfPresets><tt:HomeSupported>true</tt:HomeSupported></tptz:PTZNode>',
            'GetStatus': f'<tptz:PTZStatus><tt:Position><tt:PanTilt x="0.25" y="-0.5" space="{SP}PanTiltSpaces/PositionGenericSpace"/><tt:Zoom x="0.1" space="{SP}ZoomSpaces/PositionGenericSpace"/></tt:Position><tt:MoveStatus><tt:PanTilt>IDLE</tt:PanTilt><tt:Zoom>IDLE</tt:Zoom></tt:MoveStatus><tt:UtcTime>2027-01-01T00:00:00Z</tt:UtcTime></tptz:PTZStatus>',
            'GetPresets': ''.join(f'<tptz:Preset token="{k}"><tt:Name>{v}</tt:Name></tptz:Preset>' for k, v in presets.items()),
            'SetPreset': '<tptz:PresetToken>4</tptz:PresetToken>',
            'GetRules': '<tan:Rule Name="Front gate" Type="tt:LineDetector"><tt:Parameters><tt:SimpleItem Name="Direction" Value="Any"/><tt:ElementItem Name="Segments"><tt:Polyline><tt:Point x="-0.5" y="0"/><tt:Point x="0.5" y="0.1"/></tt:Polyline></tt:ElementItem></tt:Parameters></tan:Rule><tan:Rule Name="Odd one" Type="tt:NotListed"><tt:Parameters><tt:SimpleItem Name="Level" Value="3"/></tt:Parameters></tan:Rule>',
            'GetSupportedRules': f'<tan:SupportedRules><tt:RuleContentSchemaLocation>http://{host}:{port}/rules.xsd</tt:RuleContentSchemaLocation><tt:RuleDescription Name="tt:LineDetector" maxInstances="8"><tt:Parameters><tt:SimpleItemDescription Name="Direction" Type="sim:Direction" xmlns:sim="urn:simulated"/><tt:SimpleItemDescription Name="Undescribed" Type="tt:IntList"/><tt:ElementItemDescription Name="Segments" Type="tt:Polyline"/></tt:Parameters>'
                                 '<tt:Messages IsProperty="false"><tt:Source><tt:SimpleItemDescription Name="VideoSource" Type="tt:ReferenceToken"/></tt:Source><tt:Data><tt:SimpleItemDescription Name="ObjectId" Type="xs:string" xmlns:xs="http://www.w3.org/2001/XMLSchema"/></tt:Data><tt:ParentTopic>tns1:RuleEngine/LineDetector/Crossed</tt:ParentTopic></tt:Messages></tt:RuleDescription></tan:SupportedRules>',
            'GetAnalyticsModules': '<tan:AnalyticsModule Name="Motion" Type="tt:CellMotionEngine"><tt:Parameters><tt:SimpleItem Name="Sensitivity" Value="60"/></tt:Parameters></tan:AnalyticsModule>',
            'GetSupportedAnalyticsModules': f'<tan:SupportedAnalyticsModules><tt:AnalyticsModuleContentSchemaLocation>http://{host}:{port}/rules.xsd</tt:AnalyticsModuleContentSchemaLocation><tt:AnalyticsModuleDescription Name="tt:CellMotionEngine"><tt:Parameters><tt:SimpleItemDescription Name="Sensitivity" Type="sim:Level" xmlns:sim="urn:simulated"/></tt:Parameters></tt:AnalyticsModuleDescription></tan:SupportedAnalyticsModules>',
            'GetMoveOptions': f'<timg:MoveOptions><tt:Continuous><tt:Speed><tt:Min>-1</tt:Min><tt:Max>1</tt:Max></tt:Speed></tt:Continuous></timg:MoveOptions>',
        }.get(op, '')
        x = 'tan' if TAN in q else 'tptz' if PTZ in q else 'trt' if TRT in q else 'timg' if TIM in q else 'tds'
        s.env(f'<{x}:{op}Response>{body}</{x}:{op}Response>')
def discovery():
    k = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); k.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    k.bind(('', 3702))
    k.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton('239.255.255.250') + socket.inet_aton(host))
    i = 0
    while True:
        d, a = k.recvfrom(65535); q = d.decode(errors='replace')
        if 'Probe>' not in q or 'ProbeMatch' in q: continue
        i += 1; mid = field(q, 'MessageID'); log.write('PROBE\n'); times.write(f'{time.time() - T0:.1f} PROBE {mid} {"both" if "Device<" in q else "IPv6 only"}\n')
        k.sendto(f'''<?xml version="1.0" encoding="utf-8"?><e:Envelope xmlns:e="http://www.w3.org/2003/05/soap-envelope" xmlns:w="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:dn="http://www.onvif.org/ver10/network/wsdl"><e:Header><w:MessageID>uuid:00000000-0000-0000-0000-{i:012d}</w:MessageID><w:RelatesTo>{mid}</w:RelatesTo><w:To>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</w:To><w:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/ProbeMatches</w:Action><d:AppSequence InstanceId="1" MessageNumber="{i}"/></e:Header><e:Body><d:ProbeMatches><d:ProbeMatch><w:EndpointReference><w:Address>urn:uuid:11111111-2222-3333-4444-{port:012d}</w:Address></w:EndpointReference><d:Types>dn:NetworkVideoTransmitter</d:Types><d:Scopes>onvif://www.onvif.org/name/{name} onvif://www.onvif.org/location/Test</d:Scopes><d:XAddrs>http://[::1]:{port}/onvif/device_service{f" http://169.254.5.1:{port}/onvif/device_service " + URL if "Device<" in q else ""}</d:XAddrs><d:MetadataVersion>1</d:MetadataVersion></d:ProbeMatch></d:ProbeMatches></e:Body></e:Envelope>'''.encode(), a)
class V6(ThreadingHTTPServer): address_family = socket.AF_INET6
if discover: threading.Thread(target=V6(('::1', port), H).serve_forever, daemon=True).start()
if discover: threading.Thread(target=discovery, daemon=True).start()
ThreadingHTTPServer(('0.0.0.0', port), H).serve_forever()
