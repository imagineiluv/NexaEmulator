using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Mcp;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>콘솔 모드가 돌려주는 종료 코드. 스크립트·작업 스케줄러가 본다.</summary>
    public static class HeadlessExitCode
    {
        /// <summary>정상으로 끝났다(설정 검사만 했으면 오류가 없다).</summary>
        public const int Ok = 0;

        /// <summary>인자가 틀렸다.</summary>
        public const int Usage = 1;

        /// <summary>설정 파일을 읽지 못했거나 검사에서 오류가 났다.</summary>
        public const int Settings = 2;

        /// <summary>켜 둔 장치 가운데 띄우지 못한 것이 있다(나머지는 돌렸다). 하나도 못 띄웠으면 바로 끝난다.</summary>
        public const int Device = 3;

        /// <summary>기대 시험(<c>--expect</c>)에서 실패한 기대가 있다.</summary>
        public const int ExpectationFailed = 4;

        /// <summary>통신 기록 재생(<c>--replay</c>)·부하 시험(<c>--bench</c>)에서 거절되거나 응답을 못 받은 요청이 있다.</summary>
        public const int ClientFailed = 5;

        /// <summary>같은 설정 파일로 이미 돌고 있다(다른 콘솔 창이나 서비스).</summary>
        public const int AlreadyRunning = 6;

        /// <summary>서비스 설치·제거(sc.exe)가 실패했다. 관리자 권한이 없을 때가 많다.</summary>
        public const int Service = 7;

        /// <summary>기대 시험을 끝내기 전에 멈췄다(Ctrl+C, 창 닫기). 끝까지 보지 않았으므로 통과로 치지 않는다.</summary>
        public const int Stopped = 8;

        /// <summary>기대는 모두 통과했지만 결과 파일(<c>--report</c>)을 쓰지 못했다.</summary>
        public const int ReportFailed = 9;

        /// <summary>종료 코드와 그 뜻(예: "종료 코드 4: 실패한 기대가 있다").</summary>
        public static string Describe(int code) => "종료 코드 " + code.ToString(System.Globalization.CultureInfo.InvariantCulture) + ": " + code switch
        {
            Ok => "정상",
            Usage => "인자 오류",
            Settings => "설정·워크플로우·기대 파일 오류",
            Device => "띄우지 못한 장치가 있다",
            ExpectationFailed => "실패한 기대가 있다",
            ClientFailed => "거절되거나 응답을 못 받은 요청이 있다",
            AlreadyRunning => "같은 설정 파일로 이미 돌고 있다",
            Service => "서비스 설치·제거가 실패했다",
            Stopped => "끝까지 보기 전에 멈췄다",
            ReportFailed => "결과 파일을 쓰지 못했다",
            _ => "끝나지 못했다",
        };
    }

    /// <summary>클라이언트로 붙을 곳(호스트:포트).</summary>
    public sealed class ClientTarget
    {
        public ClientTarget(string host, int port)
        {
            Host = host;
            Port = port;
        }

        public string Host { get; }

        public int Port { get; }

        /// <summary>"127.0.0.1:5000" 꼴을 읽는다. 틀리면 <see cref="ArgumentException"/>.</summary>
        public static ClientTarget Parse(string text, string option)
        {
            var s = (text ?? string.Empty).Trim();
            var colon = s.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(s.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535)
                throw new ArgumentException(option + " '" + text + "'는 호스트:포트가 아니다(예: 127.0.0.1:5000).");
            return new ClientTarget(s.Substring(0, colon), port);
        }
    }

    /// <summary>콘솔 모드의 선택. <see cref="Parse"/>가 명령줄 인자에서 만든다.</summary>
    public sealed class HeadlessOptions
    {
        public const string Usage =
            "사용법: NexaEmulator.Console.exe <설정 파일.yaml> [--check [--strict]] [--verbose] [--seconds N] [--remote 포트]\n" +
            "        NexaEmulator.Console.exe <설정 파일.yaml> --expect <기대 파일.yaml> [--report <결과.xml|.trx>] [--free-ports]\n" +
            "        NexaEmulator.Console.exe --replay <comm-날짜.log> --target 호스트:포트 [--device 장치] [--speed N|max] [--from 시각] [--to 시각]\n" +
            "        NexaEmulator.Console.exe --bench 호스트:포트 [--address D2000] [--count N] [--write] [--connections N] [--requests N | --seconds N] [--interval ms]\n" +
            "        NexaEmulator.Console.exe --smd-from-log <SECS 로그> [--out <파일.smd>] [--log-format 이름] [--log-writer host] [--names <기존.smd>] [--formats 폴더]\n" +
            "        NexaEmulator.Console.exe <설정 파일.yaml> --mcp\n" +
            "        NexaEmulator.Console.exe <설정 파일.yaml> --init-agent [--update]\n" +
            "        NexaEmulator.Console.exe <설정 파일.yaml> --install-service [--service-name 이름] [--remote 포트] [--verbose]\n" +
            "        NexaEmulator.Console.exe --uninstall-service [--service-name 이름]\n" +
            "        NexaEmulator.Console.exe --version\n" +
            "\n" +
            "  창 없이 설정 파일의 장치를 띄운다. Ctrl+C(또는 창 닫기)로 끝낸다. 기록 파일은 화면과 같이 남는다.\n" +
            "\n" +
            "  --check       띄우지 않고 설정과 워크플로우를 검사한다(컴파일 오류, 없는 태그·항목). 오류가 있으면 종료 코드 2.\n" +
            "  --strict      --check에서 경고가 있어도 종료 코드 2로 끝낸다.\n" +
            "  --verbose, -v 받은 쓰기와 잘 끝난 워크플로우 진행도 모두 보인다.\n" +
            "                없으면 연결·끊김, 끝난 실행(간격 트리거 제외), 실패·알림, 오류만.\n" +
            "  --seconds N   N초 돌고 끝낸다(시험·스크립트용). --expect와 같이 쓰면 기대 파일의 timeout보다 짧을 때 그만큼만 본다.\n" +
            "  --expect F    기대 시험: 띄운 뒤 기대 파일 F의 조건(예: REQ 뒤 3초 안에 REPLY 1)을 본다. F에 * ?를 쓰면(예: \"*.expect.yaml\")\n" +
            "                맞는 파일을 이름 순으로 하나씩 돌린다(파일마다 새로 띄운다. \"**/*.expect.yaml\"은 하위 폴더 것도).\n" +
            "                지금 폴더에 없으면 설정 폴더에서 찾고, 없으면 경고 뒤 0.\n" +
            "                모두 정해지면(또는 timeout에) 닫고, 실패한 기대가 있으면 종료 코드 4, 그 전에 멈추면 8.\n" +
            "  --report F    기대 시험 결과 파일. 확장자 .trx면 TRX, 아니면 JUnit XML(기대 파일이 여럿이면 모두 한 파일에). 쓰지 못하면 종료 코드 9.\n" +
            "  --free-ports  기대 시험을 설정의 포트 대신 빈 포트에 따로 띄워 한다. 같은 설정이 화면·서비스에서 돌거나 포트를\n" +
            "                다른 프로그램이 써도 된다. 실제 클라이언트는 붙지 않고(client 단계만 쓴다), 기록 파일은 남기지 않는다.\n" +
            "  --remote P    원격 제어(HTTP, JSON)를 127.0.0.1:P에서 켠다(설정의 remote보다 앞선다). GET /api가 목록을 보인다.\n" +
            "  --mcp         MCP 서버(stdio, 한 줄에 JSON 하나)로 돈다. 에이전트가 장치·MAP 찾기·노드 목록·검사·기대 시험과\n" +
            "                띄운 장치의 태그 읽기·쓰기·워크플로우 실행을 도구로 부른다. 파일은 쓰지 않는다. 입력이 닫히면 끝난다.\n" +
            "  --init-agent  설정 파일 폴더에 NexaCoder용 AGENTS.md(폴더 설명·규칙·워크플로우 레시피)와 nexacoder.json(이 MCP 서버,\n" +
            "                고친 뒤 저절로 도는 --check --strict와 기대 시험, 묻지 않을 읽기 도구)을 쓴다. 있는 파일은 덮어쓰지 않는다.\n" +
            "  --update      --init-agent와 같이: 이미 있는 키트 파일을 이 버전의 내용으로 바꾼다. 다른 파일은 옛 것을 이름.날짜-시각.bak으로 남긴다.\n" +
            "\n" +
            "  클라이언트로 붙는 일(설정 파일 없이):\n" +
            "  --replay F    통신 기록 F의 클라이언트 쓰기(구분 \"쓰기\")를 --target에 MC 3E 일괄 쓰기로 다시 보낸다. 기록의 시각 간격대로.\n" +
            "  --target H:P  재생할 곳. 에뮬레이터든 실제 PLC든 된다.\n" +
            "  --device D    기록에 쓰기가 있는 장치가 여럿이면 하나를 고른다.\n" +
            "  --speed N     배속(2면 두 배 빠르게). max면 기다리지 않는다. 기본 1.\n" +
            "  --from, --to  재생할 시간(HH:mm[:ss] 또는 yyyy-MM-dd HH:mm[:ss]). 경계를 넣는다.\n" +
            "  --bench H:P   부하 시험: 같은 주소를 읽거나(쓰거나) 응답 시간(최소·평균·중간·90%·99%·최대)과 초당 요청 수를 잰다.\n" +
            "  --address A   부하 시험 주소. 기본 D0.          --count N        요청 하나의 워드 수(1~960). 기본 1.\n" +
            "  --write       읽기 대신 쓰기(값은 요청 차례).   --connections N  동시 연결 수(1~64). 기본 1.\n" +
            "  --requests N  모든 연결을 합친 요청 수. --requests·--seconds가 없으면 1000.\n" +
            "  --interval ms 연결마다 요청 사이에 쉬는 시간. 기본 0(응답을 받으면 바로 다음).\n" +
            "  --ascii       ASCII 3E 프레임으로 보낸다(기본 바이너리).  --timeout S  응답 하나를 기다리는 초. 기본 5.\n" +
            "\n" +
            "  SECS 도구(설정 파일 없이):\n" +
            "  --smd-from-log F  SECS 로그 F의 메시지에서 SMD 정의를 만들어 파일로 쓴다(SECS 창의 로그 뷰어 \"SMD 만들기\"와 같다).\n" +
            "                    같은 구조는 정의 하나로 합치고, 요청과 응답이 로그에 다 있으면 그 SMD로 자동 응답이 된다.\n" +
            "  --out F           만들 SMD 파일. 없으면 로그 옆에 같은 이름의 .smd. 있는 파일은 덮어쓰지 않는다(종료 코드 2).\n" +
            "  --log-format N    로그 형식을 이름으로 고른다. 없으면 가장 잘 읽히는 형식을 고른다.\n" +
            "  --log-writer W    로그를 남긴 쪽: equipment(기본) 또는 host. 보냄·받음을 H->E, H<-E로 바꿀 때 쓴다.\n" +
            "  --names F         메시지와 항목 이름을 가져올 SMD(구조가 같은 정의의 이름을 쓴다).\n" +
            "  --formats D       로그 형식 파일(*.json)이 있는 폴더. 사용자 폴더와 프로그램 옆 예제 폴더보다 먼저 본다.\n" +
            "\n" +
            "  Windows 서비스(관리자 권한):\n" +
            "  --install-service    이 설정 파일로 도는 서비스를 만든다(LocalService 계정, 자동 시작, 지연, 실패하면 다시 띄움). 콘솔 줄은 기록 폴더의 service-날짜.log.\n" +
            "  --uninstall-service  서비스를 멈추고 지운다.\n" +
            "  --service-name N     서비스 이름. 기본 NexaEmulator. 설정 파일마다 다른 이름으로 여럿 둘 수 있다.\n" +
            "  --service            서비스 관리자가 띄울 때 쓰는 모드(직접 쓰지 않는다).\n" +
            "  같은 설정 파일로는 하나만 돈다(콘솔 창·서비스 합쳐, --free-ports 기대 시험은 빼고). 상태 끝점은 원격 제어의 GET /api/health(정상 200, 못 띄운 장치가 있으면 503).\n" +
            "\n" +
            "  --version     버전과 커밋을 보이고 끝낸다.\n" +
            "  --help, -h    이 글을 보인다.\n" +
            "\n" +
            "  종료 코드: 0 정상(기대 시험은 모두 통과), 1 인자 오류, 2 설정·기대 파일·통신 기록 오류, 3 띄우지 못한 장치가 있다, 4 실패한 기대가 있다,\n" +
            "            5 재생·부하 시험에서 거절되거나 응답을 못 받은 요청이 있다, 6 같은 설정 파일로 이미 돌고 있다, 7 서비스 설치·제거 실패,\n" +
            "            8 기대 시험을 끝내기 전에 멈췄다, 9 기대 시험 결과 파일을 쓰지 못했다.";

        /// <summary>설정 파일 경로.</summary>
        public string SettingsPath { get; set; } = string.Empty;

        /// <summary>띄우지 않고 설정과 워크플로우를 검사한다.</summary>
        public bool CheckOnly { get; set; }

        /// <summary>검사에서 경고도 실패로 본다(<see cref="CheckOnly"/>와 같이 쓴다).</summary>
        public bool Strict { get; set; }

        /// <summary>받은 쓰기와 잘 끝난 진행도 모두 보인다.</summary>
        public bool Verbose { get; set; }

        /// <summary>이만큼 돌고 끝낸다. null이면 취소될 때까지.</summary>
        public TimeSpan? Duration { get; set; }

        /// <summary>도움말을 달라고 했다.</summary>
        public bool Help { get; set; }

        /// <summary>버전을 달라고 했다.</summary>
        public bool ShowVersion { get; set; }

        /// <summary>기대 파일 경로. 있으면 기대 시험으로 돈다.</summary>
        public string? ExpectPath { get; set; }

        /// <summary>기대 시험 결과 파일(JUnit XML 또는 .trx).</summary>
        public string? ReportPath { get; set; }

        /// <summary>원격 제어 포트(127.0.0.1). 주면 설정의 remote보다 앞선다.</summary>
        public int? RemotePort { get; set; }

        /// <summary>재생할 통신 기록 파일. 있으면 재생으로 돈다.</summary>
        public string? ReplayPath { get; set; }

        /// <summary>재생할 장치(기록에 장치가 여럿일 때).</summary>
        public string? ReplayDevice { get; set; }

        public string? ReplayFrom { get; set; }

        public string? ReplayTo { get; set; }

        /// <summary>재생 배속. 0이면 기다리지 않는다.</summary>
        public double Speed { get; set; } = 1;

        /// <summary>부하 시험으로 돈다.</summary>
        public bool IsBench { get; set; }

        /// <summary>재생·부하 시험이 붙을 곳.</summary>
        public ClientTarget? Target { get; set; }

        /// <summary>재생·부하 시험을 ASCII 프레임으로.</summary>
        public bool Ascii { get; set; }

        /// <summary>재생·부하 시험에서 응답 하나를 기다리는 시간.</summary>
        public TimeSpan ClientTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public McDevice BenchDevice { get; set; } = McDevice.D;

        public int BenchStart { get; set; }

        public int BenchCount { get; set; } = 1;

        public bool BenchWrite { get; set; }

        public int BenchConnections { get; set; } = 1;

        public int? BenchRequests { get; set; }

        public TimeSpan BenchInterval { get; set; }

        /// <summary>서비스 관리자가 띄운 서비스 모드(<c>--service</c>).</summary>
        public bool ServiceMode { get; set; }

        /// <summary>서비스를 설치한다(<c>--install-service</c>).</summary>
        public bool InstallService { get; set; }

        /// <summary>서비스를 지운다(<c>--uninstall-service</c>).</summary>
        public bool UninstallService { get; set; }

        /// <summary>서비스 이름.</summary>
        public string ServiceName { get; set; } = ServiceCommands.DefaultName;

        /// <summary>MCP 서버(stdio)로 돈다(<c>--mcp</c>). 에이전트가 도구로 부른다.</summary>
        public bool Mcp { get; set; }

        /// <summary>설정 파일 폴더에 에이전트 키트(AGENTS.md, nexacoder.json)를 쓴다(<c>--init-agent</c>).</summary>
        public bool InitAgent { get; set; }

        /// <summary><c>--init-agent --update</c>: 이미 쓴 키트 파일을 새 내용으로 바꾼다(옛 파일은 .bak으로 남긴다).</summary>
        public bool UpdateKit { get; set; }

        /// <summary>키트의 nexacoder.json에 적을 콘솔 exe(콘솔이 제 경로를 넣는다). 비우면 이 프로그램 폴더의 NexaEmulator.Console.exe.</summary>
        public string? ConsolePath { get; set; }

        /// <summary>
        /// 설정의 포트 대신 빈 포트로 따로 띄운다(<c>--free-ports</c>, MCP). 같은 설정 파일이 화면·서비스에서 돌아도 된다(하나만 도는 표시를 잡지 않는다).
        /// 설정의 원격 제어는 끄고(<see cref="RemotePort"/>를 주면 그 포트), 기록 파일은 남기지 않는다(그쪽 기록과 섞이지 않게).
        /// 기대 시험의 client 단계와 MCP의 클라이언트 쓰기는 실제로 연 포트로 가므로 그대로 된다.
        /// </summary>
        public bool FreePorts { get; set; }

        /// <summary>
        /// 에이전트가 읽을 기록: 받은 클라이언트 쓰기와, 간격 트리거가 아닌 워크플로우의 진행을 모두 적는다(MCP가 띄울 때).
        /// <see cref="Verbose"/>는 간격 트리거까지 적는다.
        /// </summary>
        internal bool AgentLog { get; set; }

        /// <summary>장치를 띄우고 원격 제어까지 켠 뒤 부른다(MCP가 원격 제어 주소를 알려고). 기대 시험 전에 부른다.</summary>
        internal Action<EmulatorHost>? Started { get; set; }

        /// <summary>설정 파일 없이 클라이언트로 붙는 일(재생·부하 시험)인지.</summary>
        public bool IsClientMode => ReplayPath != null || IsBench;

        /// <summary><c>--smd-from-log</c>: SMD를 만들 SECS 로그 파일.</summary>
        public string? SmdFromLogPath { get; set; }

        /// <summary><c>--out</c>: 만들 SMD 파일. 없으면 로그 옆에 같은 이름의 .smd.</summary>
        public string? SmdOutPath { get; set; }

        /// <summary><c>--log-format</c>: 로그 형식 이름. 없으면 가장 잘 읽히는 형식.</summary>
        public string? LogFormatName { get; set; }

        /// <summary><c>--log-writer host</c>: 로그를 남긴 쪽이 호스트다(기본은 장비).</summary>
        public bool LogWriterIsHost { get; set; }

        /// <summary><c>--names</c>: 이름을 가져올 SMD.</summary>
        public string? SmdNamesPath { get; set; }

        /// <summary><c>--formats</c>: 로그 형식 파일 폴더.</summary>
        public string? LogFormatFolder { get; set; }

        /// <summary>명령줄 인자를 읽는다. 틀리면 이유를 담은 <see cref="ArgumentException"/>.</summary>
        public static HeadlessOptions Parse(IReadOnlyList<string> args)
        {
            if (args is null) throw new ArgumentNullException(nameof(args));
            var options = new HeadlessOptions();
            var given = new HashSet<string>(StringComparer.Ordinal);
            string Value(ref int index, string option, string example)
            {
                if (index + 1 >= args.Count) throw new ArgumentException(option + " 뒤에 값을 적는다(예: " + option + " " + example + ").");
                return args[++index];
            }

            int Whole(string text, string option, int min, int max)
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
                    throw new ArgumentException(option + " '" + text + "'는 " + min.ToString(CultureInfo.InvariantCulture) + "~" + max.ToString(CultureInfo.InvariantCulture) + " 안의 정수가 아니다.");
                return value;
            }

            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                var key = arg.ToLowerInvariant();
                if (key.StartsWith("--", StringComparison.Ordinal)) given.Add(key);
                switch (key)
                {
                    case "--replay":
                        options.ReplayPath = Value(ref i, arg, "comm-20261219.log");
                        break;
                    case "--target":
                        options.Target = ClientTarget.Parse(Value(ref i, arg, "127.0.0.1:5000"), arg);
                        break;
                    case "--device":
                        options.ReplayDevice = Value(ref i, arg, "EQ01_PLC");
                        break;
                    case "--speed":
                    {
                        var text = Value(ref i, arg, "2");
                        if (string.Equals(text, "max", StringComparison.OrdinalIgnoreCase)) options.Speed = 0;
                        else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && speed > 0 && speed <= 1000) options.Speed = speed;
                        else throw new ArgumentException("--speed '" + text + "'는 0보다 크고 1000 이하인 배속이나 max가 아니다.");
                        break;
                    }

                    case "--from":
                        options.ReplayFrom = Value(ref i, arg, "09:30");
                        break;
                    case "--to":
                        options.ReplayTo = Value(ref i, arg, "10:00");
                        break;
                    case "--ascii":
                        options.Ascii = true;
                        break;
                    case "--timeout":
                    {
                        var text = Value(ref i, arg, "5");
                        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var timeout) || timeout <= 0 || timeout > 600)
                            throw new ArgumentException("--timeout '" + text + "'는 0보다 크고 600 이하인 초가 아니다.");
                        options.ClientTimeout = TimeSpan.FromSeconds(timeout);
                        break;
                    }

                    case "--service":
                        options.ServiceMode = true;
                        break;
                    case "--install-service":
                        options.InstallService = true;
                        break;
                    case "--uninstall-service":
                        options.UninstallService = true;
                        break;
                    case "--service-name":
                        options.ServiceName = Value(ref i, arg, "NexaEmulator-EQ01");
                        if (!ServiceCommands.IsValidName(options.ServiceName))
                            throw new ArgumentException("--service-name '" + options.ServiceName + "'는 영문·숫자·_·.·-로 된 80자 이하가 아니다.");
                        break;
                    case "--bench":
                        options.IsBench = true;
                        options.Target = ClientTarget.Parse(Value(ref i, arg, "127.0.0.1:5000"), arg);
                        break;
                    case "--address":
                    {
                        var text = Value(ref i, arg, "D2000");
                        if (!DeviceAddress.TryParse(text, out var device, out var start))
                            throw new ArgumentException("--address '" + text + "'를 읽지 못했다(예: D2000, W1A0, ZR100).");
                        options.BenchDevice = device;
                        options.BenchStart = start;
                        break;
                    }

                    case "--count":
                        options.BenchCount = Whole(Value(ref i, arg, "10"), arg, 1, 960);
                        break;
                    case "--write":
                        options.BenchWrite = true;
                        break;
                    case "--connections":
                        options.BenchConnections = Whole(Value(ref i, arg, "4"), arg, 1, 64);
                        break;
                    case "--requests":
                        options.BenchRequests = Whole(Value(ref i, arg, "1000"), arg, 1, int.MaxValue - 1000);
                        break;
                    case "--interval":
                        options.BenchInterval = TimeSpan.FromMilliseconds(Whole(Value(ref i, arg, "100"), arg, 0, 3600000));
                        break;
                    case "--help":
                    case "-h":
                    case "/?":
                        options.Help = true;
                        break;
                    case "--version":
                        options.ShowVersion = true;
                        break;
                    case "--check":
                        options.CheckOnly = true;
                        break;
                    case "--strict":
                        options.Strict = true;
                        break;
                    case "--verbose":
                    case "-v":
                        options.Verbose = true;
                        break;
                    case "--seconds":
                        if (i + 1 >= args.Count) throw new ArgumentException("--seconds 뒤에 초를 적는다(예: --seconds 30).");
                        if (!double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0 || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                            throw new ArgumentException("--seconds '" + args[i] + "'는 0보다 큰 초가 아니다.");
                        options.Duration = TimeSpan.FromSeconds(seconds);
                        break;
                    case "--expect":
                        if (i + 1 >= args.Count) throw new ArgumentException("--expect 뒤에 기대 파일을 적는다(예: --expect lot.expect.yaml).");
                        options.ExpectPath = args[++i];
                        break;
                    case "--remote":
                        if (i + 1 >= args.Count) throw new ArgumentException("--remote 뒤에 포트를 적는다(예: --remote 8790).");
                        if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port > 65535)
                            throw new ArgumentException("--remote '" + args[i] + "'는 0~65535 포트가 아니다.");
                        options.RemotePort = port;
                        break;
                    case "--mcp":
                        options.Mcp = true;
                        break;
                    case "--init-agent":
                        options.InitAgent = true;
                        break;
                    case "--update":
                        options.UpdateKit = true;
                        break;
                    case "--free-ports":
                        options.FreePorts = true;
                        break;
                    case "--smd-from-log":
                        options.SmdFromLogPath = Value(ref i, arg, "equipment.log");
                        break;
                    case "--out":
                        options.SmdOutPath = Value(ref i, arg, "equipment.smd");
                        break;
                    case "--log-format":
                        options.LogFormatName = Value(ref i, arg, "\"예제 업체\"");
                        break;
                    case "--log-writer":
                    {
                        var writer = Value(ref i, arg, "host").ToLowerInvariant();
                        if (writer != "host" && writer != "equipment") throw new ArgumentException("--log-writer는 equipment 또는 host다('" + args[i] + "').");
                        options.LogWriterIsHost = writer == "host";
                        break;
                    }

                    case "--names":
                        options.SmdNamesPath = Value(ref i, arg, "equipment.smd");
                        break;
                    case "--formats":
                        options.LogFormatFolder = Value(ref i, arg, "log-formats");
                        break;
                    case "--report":
                        if (i + 1 >= args.Count) throw new ArgumentException("--report 뒤에 결과 파일을 적는다(예: --report result.xml).");
                        options.ReportPath = args[++i];
                        break;
                    default:
                        if (arg.StartsWith("-", StringComparison.Ordinal)) throw new ArgumentException("알 수 없는 옵션 '" + arg + "'.");
                        if (options.SettingsPath.Length > 0) throw new ArgumentException("설정 파일은 하나만 준다('" + options.SettingsPath + "', '" + arg + "').");
                        options.SettingsPath = arg;
                        break;
                }
            }

            var smdOptions = new[] { "--smd-from-log", "--out", "--log-format", "--log-writer", "--names", "--formats" };
            foreach (var option in smdOptions)
                if (given.Contains(option) && options.SmdFromLogPath is null) throw new ArgumentException(option + "는 --smd-from-log와 같이 쓴다.");
            if (options.SmdFromLogPath != null)
            {
                if (options.SettingsPath.Length > 0) throw new ArgumentException("--smd-from-log는 설정 파일 없이 쓴다('" + options.SettingsPath + "'는 뺀다).");
                var other = given.FirstOrDefault(o => !smdOptions.Contains(o));
                if (other != null) throw new ArgumentException(other + "는 --smd-from-log와 같이 쓰지 않는다.");
                return options;
            }

            if (given.Contains("--update") && !options.InitAgent) throw new ArgumentException("--update는 --init-agent와 같이 쓴다(이미 쓴 키트를 새 내용으로 바꾼다).");
            foreach (var option in new[] { "--target", "--device", "--speed", "--from", "--to" })
                if (given.Contains(option) && options.ReplayPath is null) throw new ArgumentException(option + "는 --replay와 같이 쓴다.");
            foreach (var option in new[] { "--address", "--count", "--write", "--connections", "--requests", "--interval" })
                if (given.Contains(option) && !options.IsBench) throw new ArgumentException(option + "는 --bench와 같이 쓴다.");
            foreach (var option in new[] { "--ascii", "--timeout" })
                if (given.Contains(option) && !options.IsClientMode) throw new ArgumentException(option + "는 --replay나 --bench와 같이 쓴다.");
            if (options.IsClientMode)
            {
                if (options.ReplayPath != null && options.IsBench) throw new ArgumentException("--replay와 --bench는 같이 쓰지 않는다.");
                if (options.SettingsPath.Length > 0) throw new ArgumentException("--replay·--bench는 설정 파일 없이 쓴다('" + options.SettingsPath + "'는 빼거나 따로 띄운다).");
                foreach (var option in new[] { "--check", "--strict", "--expect", "--report", "--remote", "--service", "--install-service", "--uninstall-service", "--service-name", "--mcp", "--init-agent", "--free-ports" })
                    if (given.Contains(option)) throw new ArgumentException(option + "는 --replay·--bench와 같이 쓰지 않는다.");
                if (options.ReplayPath != null && given.Contains("--seconds")) throw new ArgumentException("--seconds는 --replay와 같이 쓰지 않는다(--from·--to로 고른다).");
                if (options.ReplayPath != null && options.Target is null) throw new ArgumentException("--replay는 --target 호스트:포트와 같이 쓴다.");
                return options;
            }

            var serviceModes = new[] { "--service", "--install-service", "--uninstall-service" }.Where(given.Contains).ToList();
            if (serviceModes.Count > 1) throw new ArgumentException(string.Join("·", serviceModes) + "는 하나만 쓴다.");
            if (given.Contains("--service-name") && serviceModes.Count == 0) throw new ArgumentException("--service-name은 --install-service·--uninstall-service·--service와 같이 쓴다.");
            if (serviceModes.Count == 1)
            {
                var allowed = options.UninstallService
                    ? new[] { "--uninstall-service", "--service-name" }
                    : new[] { serviceModes[0], "--service-name", "--remote", "--verbose", "-v" };
                var other = given.FirstOrDefault(o => !allowed.Contains(o));
                if (other != null) throw new ArgumentException(other + "는 " + serviceModes[0] + "와 같이 쓰지 않는다.");
                if (options.UninstallService && options.SettingsPath.Length > 0) throw new ArgumentException("--uninstall-service는 설정 파일 없이 쓴다(--service-name으로 고른다).");
                if (!options.UninstallService && options.SettingsPath.Length == 0) throw new ArgumentException(serviceModes[0] + "는 설정 파일과 같이 쓴다.");
                return options;
            }

            if (options.InitAgent)
            {
                var other = given.FirstOrDefault(o => o != "--init-agent" && o != "--update");
                if (other != null) throw new ArgumentException(other + "는 --init-agent와 같이 쓰지 않는다.");
                if (options.SettingsPath.Length == 0) throw new ArgumentException("--init-agent는 설정 파일과 같이 쓴다(키트를 그 폴더에 쓴다).");
                return options;
            }

            if (options.Mcp)
            {
                // 에이전트가 도구 인자로 고른다. 여기서 받는 것은 설정 파일뿐이다.
                var other = given.FirstOrDefault(o => o != "--mcp");
                if (other != null) throw new ArgumentException(other + "는 --mcp와 같이 쓰지 않는다(검사·기대 시험·원격 제어는 MCP 도구로 부른다).");
                if (options.SettingsPath.Length == 0) throw new ArgumentException("--mcp는 설정 파일과 같이 쓴다.");
                return options;
            }

            if (!options.Help && !options.ShowVersion && options.SettingsPath.Length == 0) throw new ArgumentException("설정 파일을 준다.");
            if (options.Strict && !options.CheckOnly) throw new ArgumentException("--strict는 --check와 같이 쓴다.");
            if (options.ReportPath != null && options.ExpectPath is null) throw new ArgumentException("--report는 --expect와 같이 쓴다.");
            if (options.ExpectPath != null && options.CheckOnly) throw new ArgumentException("--expect는 --check와 같이 쓰지 않는다(띄워야 본다).");
            if (options.FreePorts && options.ExpectPath is null) throw new ArgumentException("--free-ports는 --expect와 같이 쓴다(기대 시험을 빈 포트에 따로 띄운다).");
            return options;
        }
    }

    /// <summary>
    /// 창 없이 장치를 띄운다(콘솔 모드). 화면과 같은 <see cref="EmulatorHost"/>·<see cref="EmulatorLogFiles"/>를 쓰고,
    /// 장치 상태·연결·워크플로우 실패·에뮬레이터 오류를 한 줄씩 <c>output</c>에 쓴다. 취소되면 장치를 닫고 기록 파일을 비운 뒤 끝난다.
    /// </summary>
    public static class HeadlessRunner
    {
        public static async Task<int> RunAsync(HeadlessOptions options, TextWriter output, CancellationToken stop)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (output is null) throw new ArgumentNullException(nameof(output));
            if (options.SmdFromLogPath != null) return NexaEmulator.Secs.SecsCommands.SmdFromLog(options, TextWriter.Synchronized(output));
            if (options.ReplayPath != null) return await CommLogReplayer.RunConsoleAsync(options, TextWriter.Synchronized(output), stop).ConfigureAwait(false);
            if (options.IsBench) return await McBench.RunConsoleAsync(options, TextWriter.Synchronized(output), stop).ConfigureAwait(false);
            var console = new Lines(output);

            EmulatorSettings settings;
            var path = Path.GetFullPath(options.SettingsPath);
            try
            {
                settings = EmulatorSettings.Load(path);
            }
            catch (Exception ex)
            {
                console.Write(null, "오류", "설정을 읽지 못했다(" + path + "): " + ex.Message);
                return HeadlessExitCode.Settings;
            }

            if (options.CheckOnly) return Check(settings, path, options.Strict, console);
            if (options.InitAgent)
                return InitAgent(settings, path, options.ConsolePath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NexaEmulator.Console.exe"), options.UpdateKit, console);

            // 기대 파일은 띄우기 전에 모두 읽는다(틀린 파일로 장치를 띄웠다 닫지 않게).
            List<ExpectationFile>? expectations = null;
            if (options.ExpectPath != null)
            {
                IReadOnlyList<string> expectPaths;
                try
                {
                    expectPaths = ExpectationFile.Resolve(options.ExpectPath);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                {
                    console.Write(null, "오류", "기대 파일을 찾지 못했다(" + options.ExpectPath + "): " + ex.Message);
                    return HeadlessExitCode.Settings;
                }

                // 다른 폴더에서 불렀으면 설정 파일 폴더에서도 찾는다(MCP emu_expect와 같다). 지금 폴더에 맞는 파일이 없다고
                // 시험 없이 통과로 끝나면, 저장소 맨 위에서 돌린 CI가 아무것도 보지 않고 통과한다.
                var nearSettings = Path.Combine(Path.GetDirectoryName(path)!, options.ExpectPath);
                if (expectPaths.Count == 0 && ExpectationFile.IsPattern(options.ExpectPath) && !Path.IsPathRooted(options.ExpectPath) &&
                    !string.Equals(ExpectationFile.FullPath(nearSettings), ExpectationFile.FullPath(options.ExpectPath), StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var found = ExpectationFile.Resolve(nearSettings);
                        if (found.Count > 0)
                        {
                            console.Write(null, null, "지금 폴더에 맞는 기대 파일이 없어 설정 파일 폴더에서 찾았다: " + ExpectationFile.FullPath(nearSettings));
                            expectPaths = found;
                        }
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                    {
                        // 설정 파일 폴더에는 그 하위 폴더가 없다. 지금 폴더 기준으로 아래에서 알린다.
                    }
                }

                if (expectPaths.Count == 0)
                {
                    // 키트의 자동 검사는 기대 파일이 생기기 전부터 *.expect.yaml을 돌린다: 없으면 통과로 끝낸다.
                    var searched = ExpectationFile.FullPath(options.ExpectPath) +
                                   (ExpectationFile.IsPattern(options.ExpectPath) && !Path.IsPathRooted(options.ExpectPath) &&
                                    !string.Equals(ExpectationFile.FullPath(nearSettings), ExpectationFile.FullPath(options.ExpectPath), StringComparison.OrdinalIgnoreCase)
                                       ? ", " + ExpectationFile.FullPath(nearSettings)
                                       : string.Empty);
                    console.Write(null, "경고", "기대 파일이 없다(" + searched + "에 맞는 파일): 시험할 것이 없어 띄우지 않고 끝낸다.");
                    return HeadlessExitCode.Ok;
                }

                expectations = new List<ExpectationFile>();
                foreach (var expectPath in expectPaths)
                {
                    try
                    {
                        expectations.Add(ExpectationFile.Load(expectPath));
                    }
                    catch (Exception ex)
                    {
                        console.Write(null, "오류", "기대 파일을 읽지 못했다(" + expectPath + "): " + ex.Message);
                        return HeadlessExitCode.Settings;
                    }
                }
            }

            // 같은 설정 파일로는 하나만 돈다(포트가 겹쳐 반쯤 뜨는 일을 막는다). 빈 포트로 따로 띄우면 겹칠 것이 없다.
            string? busy = null;
            using var guard = options.FreePorts ? null : InstanceGuard.TryAcquire(path, out busy);
            if (guard is null && !options.FreePorts)
            {
                console.Write(null, "오류", busy + " 하나만 띄운다(" + path + "). 서비스로 설치했으면 sc.exe stop으로 멈춘 뒤 띄운다.");
                return HeadlessExitCode.AlreadyRunning;
            }

            if (options.RemotePort is int remotePort)
            {
                // 포트만 바꾼다. 설정의 토큰은 그대로 쓴다.
                settings.Remote = settings.Remote?.Clone() ?? new RemoteSettings();
                settings.Remote.Enabled = true;
                settings.Remote.Port = remotePort;
            }
            else if (options.FreePorts)
            {
                settings.Remote = null; // 화면·서비스가 같은 원격 제어 포트를 쓰고 있을 수 있다
            }

            if (options.FreePorts)
            {
                foreach (var device in settings.Devices) device.Port = 0;
            }

            console.Write(null, null, BuildInfo.ProductLine + " · 설정 " + path);
            if (options.FreePorts)
                console.Write(null, null, "빈 포트로 따로 띄운다: 설정의 포트" + (options.RemotePort is null ? "·원격 제어" : string.Empty) +
                    "·기록 파일은 쓰지 않는다. 같은 설정이 화면·서비스에서 돌아도 그쪽과 섞이지 않고, 실제 클라이언트는 붙지 않는다.");
            EventHandler<EmulatorLogEventArgs> onLog = (s, e) => console.Write(null, "오류", e.Source + ": " + e.Message, e.Timestamp);
            EmulatorLog.Logged += onLog;
            var logFiles = options.FreePorts ? null : EmulatorLogFiles.Open(settings);
            var started = false;
            try
            {
                int code;
                if (expectations is { Count: > 1 })
                {
                    (code, started) = await RunExpectationSetAsync(expectations, settings, options, logFiles, console, stop).ConfigureAwait(false);
                    return code;
                }

                (code, started) = await RunHostAsync(settings, options, logFiles, console, (host, failed) => expectations != null
                    ? RunExpectationsAsync(expectations[0], options, host, console, failed, stop)
                    : WaitAsync(options, console, failed, stop, host), startedByBody: expectations == null).ConfigureAwait(false);
                return code;
            }
            finally
            {
                // 장치를 다 닫은 뒤에 닫는다(닫히며 난 끊김까지 남게).
                logFiles?.Dispose();
                EmulatorLog.Logged -= onLog;
                if (logFiles?.Dropped > 0) console.Write(null, "경고", "기록 파일에 못 남긴 줄 " + logFiles.Dropped + "개(너무 몰렸다).");
                if (started) console.Write(null, null, "끝.");
            }
        }

        /// <summary>
        /// 장치를 띄우고 <paramref name="body"/>를 부른 뒤 닫는다. 종료 코드와, 띄웠는지(닫을 것이 있었는지).
        /// 기대 파일이 여럿이면 파일마다 부른다(기록 파일은 같이 쓴다).
        /// </summary>
        private static async Task<(int Code, bool Started)> RunHostAsync(EmulatorSettings settings, HeadlessOptions options, EmulatorLogFiles? logFiles, Lines console, Func<EmulatorHost, bool, Task<int>> body, bool startedByBody = false)
        {
            EmulatorHost? host = null;
            try
            {
                try
                {
                    host = await EmulatorHost.StartAsync(settings, engine =>
                    {
                        logFiles?.Watch(engine.Device, engine);
                        Watch(engine, console, options.Verbose, options.AgentLog);
                    }, options.FreePorts ? null : (Action<SecsLink>)(link => WatchSecs(link, console, options.Verbose || options.AgentLog))).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "띄우지 못했다: " + ex.Message);
                    return (HeadlessExitCode.Settings, false);
                }

                var failed = Report(host, console);
                if (logFiles != null) console.Write(null, null, "기록 파일 " + logFiles.Folder);
                if (host.Remote != null)
                {
                    console.Write(null, null, host.Remote.Description);
                    logFiles?.Watch(host.Remote);
                    host.Remote.Acted += (s, e) => console.Write(e.Device, null, "원격: " + e.Text, e.Timestamp);
                }

                if (host.RemoteError != null) console.Write(null, "경고", host.RemoteError);
                if (options.FreePorts && settings.Secs?.Any(s => s.Enabled) == true)
                    console.Write(null, null, "빈 포트로 따로 띄울 때는 SECS 연결(secs:)을 띄우지 않는다.");
                if (host.Devices.All(d => d.Device is null) && host.Secs.All(s => s.Link is null))
                {
                    console.Write(null, "오류", "띄운 장치가 없어 끝낸다.");
                    return (HeadlessExitCode.Device, true);
                }

                // 기다리는 쪽은 "멈추라고 할 때까지 돈다" 줄을 적은 뒤에 알린다(알림을 받은 쪽이 그 줄까지 읽는다).
                if (!startedByBody) options.Started?.Invoke(host);
                return (await body(host, failed).ConfigureAwait(false), true);
            }
            finally
            {
                try
                {
                    if (host != null) await host.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "장치를 닫다가: " + ex.Message);
                }
            }
        }

        private static async Task<int> WaitAsync(HeadlessOptions options, Lines console, bool failed, CancellationToken stop, EmulatorHost host)
        {
            console.Write(null, null, options.Duration is TimeSpan d
                ? d.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초 돌고 끝낸다(Ctrl+C로 먼저 끝낼 수 있다)."
                : options.Started != null ? "멈추라고 할 때까지 돈다." : "Ctrl+C로 끝낸다.");
            options.Started?.Invoke(host);
            try
            {
                await Task.Delay(options.Duration ?? Timeout.InfiniteTimeSpan, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ctrl+C
            }

            console.Write(null, null, "닫는 중…");
            return failed ? HeadlessExitCode.Device : HeadlessExitCode.Ok;
        }

        private static async Task<int> RunExpectationsAsync(ExpectationFile file, HeadlessOptions options, EmulatorHost host, Lines console, bool deviceFailed, CancellationToken stop)
        {
            var report = await ExecuteExpectationsAsync(file, options, host, console, stop).ConfigureAwait(false);
            if (report is null) return HeadlessExitCode.Settings;
            var reportFailed = options.ReportPath != null && !WriteReport(new[] { report }, options.ReportPath, console);
            console.Write(null, null, "닫는 중…");
            return ExitCode(report, reportFailed, deviceFailed);
        }

        /// <summary>
        /// 기대 파일 여럿을 이름 순으로 하나씩 돌린다. 파일마다 장치를 새로 띄운다(앞 파일이 남긴 값·실행이 뒤 파일에 섞이지 않게).
        /// 결과 파일(<c>--report</c>)에는 모두 넣는다. 멈추면(Ctrl+C) 남은 파일은 돌리지 않는다.
        /// </summary>
        private static async Task<(int Code, bool Started)> RunExpectationSetAsync(IReadOnlyList<ExpectationFile> files, EmulatorSettings settings, HeadlessOptions options, EmulatorLogFiles? logFiles, Lines console, CancellationToken stop)
        {
            console.Write(null, null, "기대 파일 " + files.Count + "개를 이름 순으로 하나씩 돌린다(파일마다 장치를 새로 띄운다): " + string.Join(", ", files.Select(f => FileName(f, settings))));
            var reports = new List<ExpectationReport>();
            var outcomes = new List<(string File, int Code, ExpectationReport? Report)>();
            var started = false;
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                console.Write(null, null, "── 기대 파일 " + (i + 1) + "/" + files.Count + ": " + FileName(file, settings));
                ExpectationReport? report = null;
                var (code, hostStarted) = await RunHostAsync(settings, options, logFiles, console, async (host, failed) =>
                {
                    report = await ExecuteExpectationsAsync(file, options, host, console, stop).ConfigureAwait(false);
                    console.Write(null, null, "닫는 중…");
                    return report is null ? HeadlessExitCode.Settings : ExitCode(report, false, failed);
                }).ConfigureAwait(false);
                started |= hostStarted;
                outcomes.Add((FileName(file, settings), code, report));

                // 돌리지 못한 파일도 결과 파일에 오류로 남긴다(보고 도구가 통과로 읽지 않게).
                var now = DateTimeOffset.Now;
                reports.Add(report ?? new ExpectationReport(file.DisplayName, now, now, "돌리지 못했다(종료 코드 " + code + ")", Array.Empty<ExpectationResult>(), stopped: true));
                if (code == HeadlessExitCode.Stopped || stop.IsCancellationRequested) break;
            }

            var passed = outcomes.Count(o => o.Code == HeadlessExitCode.Ok || o.Code == HeadlessExitCode.Device && o.Report is { Passed: true });
            var expected = outcomes.Sum(o => o.Report?.Results.Count ?? 0);
            var expectedPassed = outcomes.Sum(o => o.Report is { } r ? r.Results.Count - r.FailedCount : 0);
            var allPassed = passed == files.Count;
            console.Write(null, allPassed ? null : "실패", "기대 파일 " + files.Count + "개 중 " + passed + "개 통과" +
                (outcomes.Count < files.Count ? ", " + (files.Count - outcomes.Count) + "개는 멈춰서 돌리지 않았다" : string.Empty) +
                " (기대 " + expected + "개 중 " + expectedPassed + "개 통과)");
            foreach (var (name, code, report) in outcomes)
                console.Write(null, code == HeadlessExitCode.Ok ? null : "실패", "  " + name + ": " + (report is { } r ? r.Summary : "돌리지 못했다(종료 코드 " + code + ")"));

            var reportFailed = options.ReportPath != null && !WriteReport(reports, options.ReportPath, console);
            var codes = outcomes.Select(o => o.Code).ToList();
            if (outcomes.Count < files.Count || codes.Contains(HeadlessExitCode.Stopped)) return (HeadlessExitCode.Stopped, started);
            foreach (var worst in new[] { HeadlessExitCode.Settings, HeadlessExitCode.ExpectationFailed })
                if (codes.Contains(worst)) return (worst, started);
            if (reportFailed) return (HeadlessExitCode.ReportFailed, started);
            return (codes.Any(c => c != HeadlessExitCode.Ok) ? codes.First(c => c != HeadlessExitCode.Ok) : HeadlessExitCode.Ok, started);
        }

        /// <summary>결과에 적는 기대 파일 이름: 설정 파일 폴더 안이면 그 폴더 기준 경로(하위 폴더의 것도 어느 파일인지 보이게), 밖이면 파일 이름.</summary>
        private static string FileName(ExpectationFile file, EmulatorSettings settings)
        {
            if (file.Path is null) return file.DisplayName;
            var root = Path.GetFullPath(settings.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return file.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? file.Path.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/')
                : Path.GetFileName(file.Path);
        }

        /// <summary>기대 파일 하나를 띄운 장치에 돌리고 결과 줄을 적는다. 기대 파일이 장치·MAP과 맞지 않으면 null.</summary>
        private static async Task<ExpectationReport?> ExecuteExpectationsAsync(ExpectationFile file, HeadlessOptions options, EmulatorHost host, Lines console, CancellationToken stop)
        {
            using var runner = new ExpectationRunner(file, host);
            var problems = runner.Check();
            foreach (var (device, note) in runner.Notes) console.Write(device, null, note);
            if (problems.Count > 0)
            {
                foreach (var problem in problems) console.Write(null, "오류", "기대 파일: " + problem);
                return null;
            }

            runner.Message += (device, text) => console.Write(device, null, text);
            var limit = options.Duration is TimeSpan d && d < file.TimeoutValue ? d : file.TimeoutValue;
            console.Write(null, null, "기대 시험 " + file.DisplayName + ": 기대 " + file.Expectations.Count + "개" +
                (file.Client.Count > 0 ? ", 클라이언트 단계 " + file.Client.Count + "개" : string.Empty) +
                (file.Secs.Count > 0 ? ", SECS 단계 " + file.Secs.Count + "개" : string.Empty) + ", 길어도 " + DurationText.Format(limit) + " 본다(Ctrl+C로 멈춘다).");
            var report = await runner.RunAsync(options.Duration, stop).ConfigureAwait(false);
            foreach (var result in report.Results)
            {
                console.Write(result.Device, result.Passed ? null : "실패", result.Summary);
                foreach (var failure in result.Failures.Skip(1)) console.Write(result.Device, "실패", "  " + failure);
            }

            console.Write(null, report.Passed ? null : "실패", report.Summary);
            return report;
        }

        private static int ExitCode(ExpectationReport report, bool reportFailed, bool deviceFailed)
        {
            if (report.Stopped) return HeadlessExitCode.Stopped;
            if (!report.Passed) return HeadlessExitCode.ExpectationFailed;
            if (reportFailed) return HeadlessExitCode.ReportFailed;
            return deviceFailed ? HeadlessExitCode.Device : HeadlessExitCode.Ok;
        }

        /// <summary>결과 파일을 쓴다. 쓰지 못하면 오류 줄을 적고 false.</summary>
        private static bool WriteReport(IReadOnlyList<ExpectationReport> reports, string path, Lines console)
        {
            var reportPath = Path.GetFullPath(path);
            try
            {
                ExpectationReportWriter.Write(reports, reportPath);
                console.Write(null, null, (ExpectationReportWriter.IsTrx(reportPath) ? "TRX" : "JUnit XML") + " 결과 " + reportPath);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                console.Write(null, "오류", "결과 파일을 쓰지 못했다(" + reportPath + "): " + ex.Message);
                return false;
            }
        }

        private static int Check(EmulatorSettings settings, string path, bool strict, Lines console)
        {
            console.Write(null, null, "검사 " + path);
            var findings = SettingsChecker.Check(settings).Concat(WorkflowChecker.Check(settings)).ToList();
            foreach (var finding in findings.Where(f => f.Level != CheckLevel.Ok))
                console.Write(finding.Device?.Name, LevelText(finding.Level), finding.Message);
            var errors = findings.Count(f => f.Level == CheckLevel.Error);
            var warnings = findings.Count(f => f.Level == CheckLevel.Warning);
            console.Write(null, null, errors == 0 && warnings == 0 ? "문제 없음." : "오류 " + errors + "개, 경고 " + warnings + "개.");
            return errors == 0 && !(strict && warnings > 0) ? HeadlessExitCode.Ok : HeadlessExitCode.Settings;
        }

        private static int InitAgent(EmulatorSettings settings, string path, string consolePath, bool update, Lines console)
        {
            IReadOnlyList<KitFile> files;
            try
            {
                files = AgentKit.Write(settings, path, Path.GetFullPath(consolePath), update);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                console.Write(null, "오류", "에이전트 키트를 쓰지 못했다(" + Path.GetDirectoryName(path) + "): " + ex.Message);
                return HeadlessExitCode.Settings;
            }

            foreach (var file in files)
            {
                console.Write(null, null, file.Status switch
                {
                    KitFileStatus.Written => "썼다: " + file.Path,
                    KitFileStatus.Updated => "새 내용으로 바꿨다: " + file.Path + " (옛 파일은 " + Path.GetFileName(file.BackupPath!) + ". 고쳐 썼던 것이 있으면 거기서 옮긴다)",
                    KitFileStatus.Unchanged => "이미 새 내용과 같다: " + file.Path,
                    _ => "이미 있어 그대로 두었다: " + file.Path + " (새 내용으로 바꾸려면 --init-agent --update. 옛 파일은 .bak으로 남긴다)",
                });
            }
            console.Write(null, null, "자동 검사가 볼 파일: " + string.Join(", ", AgentKit.CheckedFiles(settings, path)));
            var expects = AgentKit.CheckedExpectFiles(path);
            console.Write(null, null, "기대 시험도 자동 검사로 돈다(이 폴더와 하위 폴더의 " + AgentKit.ExpectPattern + " 모두, 빈 포트에 따로 띄워서, 새로 만든 것도): " +
                (expects.Count > 0 ? "지금 " + expects.Count + "개(" + string.Join(", ", expects) + ")" : "지금은 없다(만들면 들어간다)"));
            foreach (var outside in AgentKit.OutsideFiles(settings, path))
                console.Write(null, "참고", "설정 파일 폴더 밖이라 자동 검사가 보지 않는다: " + outside);

            // 지금 실패하는 검사는 모델이 처음 고칠 때 같이 돌아간다: 미리 알린다.
            var findings = SettingsChecker.Check(settings).Concat(WorkflowChecker.Check(settings)).ToList();
            var errors = findings.Count(f => f.Level == CheckLevel.Error);
            var warnings = findings.Count(f => f.Level == CheckLevel.Warning);
            if (errors + warnings > 0)
                console.Write(null, "경고", "지금 --check --strict가 실패한다(오류 " + errors + "개, 경고 " + warnings + "개). 그대로 두면 모델이 처음 고칠 때 이것도 고치라고 받는다. --check로 보고 먼저 고친다.");
            console.Write(null, null, "이 폴더에서 NexaCoder를 열면 AGENTS.md를 읽고, 도구를 처음 쓸 때 MCP 서버 '" + AgentKit.ServerName + "'를 시작해도 되는지 묻는다. 붙는지는 nexacoder mcp로 본다.");
            return HeadlessExitCode.Ok;
        }

        private static string? LevelText(CheckLevel level) => level switch
        {
            CheckLevel.Error => "오류",
            CheckLevel.Warning => "경고",
            CheckLevel.Info => "참고",
            _ => null,
        };

        /// <summary>장치마다 한 줄. 켜 둔 장치를 띄우지 못했으면 true.</summary>
        private static bool Report(EmulatorHost host, Lines console)
        {
            var failed = false;
            foreach (var runtime in host.Devices)
            {
                if (runtime.Device is null)
                {
                    if (runtime.Settings.Enabled) failed = true;
                    console.Write(runtime.Name, runtime.Settings.Enabled ? "오류" : null,
                        (runtime.Settings.Enabled ? "띄우지 못했다: " : "띄우지 않았다: ") + runtime.Error);
                    continue;
                }

                var workflows = runtime.Engine?.Workflows.Count ?? 0;
                console.Write(runtime.Name, null, "받는 중 " + runtime.Device.LocalEndPoint + " · 워크플로우 " + workflows + "개");
                if (runtime.InitValues.Written.Count > 0) console.Write(runtime.Name, null, "IOConfig 초기값 " + runtime.InitValues.Written.Count + "개를 썼다.");
                if (runtime.Snapshot.Written.Count > 0) console.Write(runtime.Name, null, "메모리 상태 파일에서 블록 " + runtime.Snapshot.Written.Count + "개를 썼다.");
                foreach (var problem in runtime.InitValues.Problems.Concat(runtime.Snapshot.Problems)) console.Write(runtime.Name, "경고", problem);
            }

            foreach (var runtime in host.Secs)
            {
                var settings = runtime.Settings;
                if (runtime.Link is null)
                {
                    if (settings.Enabled) failed = true;
                    console.Write(runtime.Name, settings.Enabled ? "오류" : null, "SECS " + (settings.Enabled ? "띄우지 못했다: " : "띄우지 않았다: ") + runtime.Error);
                    continue;
                }

                var session = settings.ToSession();
                console.Write(runtime.Name, null,
                    "SECS " + (settings.IsHost ? "호스트" : "장비") + " · " +
                    (session.Mode == NexaGEM.Abstractions.ConnectionMode.Active ? "접속할 곳 " : "받는 곳 ") + session.Address + ":" + session.Port.ToString(CultureInfo.InvariantCulture) +
                    " · 정의 " + runtime.Link.Smd.Messages.Count + "개");
                foreach (var warning in runtime.Warnings) console.Write(runtime.Name, "경고", warning);
            }

            return failed;
        }

        /// <summary>SECS 연결의 상태와, 정의와 형식이 다른 메시지를 적는다. <paramref name="verbose"/>면 오간 메시지를 모두 적는다.</summary>
        private static void WatchSecs(SecsLink link, Lines console, bool verbose)
        {
            var name = link.Name;
            link.StateChanged += (l, connected, text) => console.Write(name, null, "SECS " + text);
            link.Message += (l, message) =>
            {
                var entry = message.Entry;
                var title = entry.DirectionText + " " + entry.SxFy + (message.Name.Length > 0 ? " " + message.Name : string.Empty);
                if (message.Differences.Count > 0)
                    console.Write(name, "경고", "SECS " + title + "의 형식이 SMD 정의와 다르다: " + string.Join(" / ", message.Differences));
                else if (entry.Problem != null)
                    console.Write(name, "경고", "SECS " + title + "의 본문을 읽지 못했다: " + entry.Problem);
                else if (verbose)
                    console.Write(name, null, "SECS " + title);
            };
        }

        private static void Watch(WorkflowEngine engine, Lines console, bool verbose, bool agent)
        {
            var device = engine.Device;
            var name = device.Name;
            device.ClientConnected += (s, e) => console.Write(name, null, "연결 " + e.RemoteEndPoint + " (#" + e.ConnectionId + ")", e.Timestamp);
            device.ClientDisconnected += (s, e) => console.Write(name, null, "끊김 " + e.RemoteEndPoint + " (#" + e.ConnectionId + ")", e.Timestamp);
            device.FaultInjected += (s, e) => console.Write(name, "경고", "통신 이상 " + e.RemoteEndPoint + " (#" + e.ConnectionId + "): " + e.Message, e.Timestamp);
            if (verbose || agent)
            {
                device.Written += (s, e) =>
                {
                    if (e.Source != McWriteSource.Client) return;
                    var blocks = string.Join(", ", device.Catalog.Blocks.Where(b => b.Overlaps(e)).Select(b => b.Name));
                    console.Write(name, null, "받은 쓰기 " + DeviceAddress.Format(e.Device, e.StartNumber) + " ×" + e.Count +
                                              (e.Unit == McAccessUnit.Bit ? "점" : string.Empty) + (blocks.Length == 0 ? string.Empty : " " + blocks), e.Timestamp);
                };
            }

            engine.Progress += (s, e) =>
            {
                if (!verbose && EmulatorLogFiles.IsRoutine(e))
                {
                    // 잘 끝난 실행은 끝 줄만(에이전트 기록은 노드 진행도), 간격 트리거는 1초에 몇 번씩 돌므로 그것도 뺀다.
                    if (!agent && e.Kind != RunEventKind.RunFinished) return;
                    if (engine.Workflows.Any(w => w.Id == e.WorkflowId && w.Trigger.Kind == TriggerKind.Interval)) return;
                }

                var problem = !EmulatorLogFiles.IsRoutine(e) && e.Kind != RunEventKind.Notice;
                console.Write(name, problem ? "경고" : null, RunText(e), e.Timestamp);
            };
        }

        internal static string RunText(RunEvent e)
        {
            var text = e.WorkflowName + " " + e.RunLabel + " " + EmulatorLogFiles.KindText(e.Kind);
            if (e.NodeId != null) text += " " + e.NodeId;
            if (e.Status != null) text += " → " + e.Status;
            if (e.Message.Length > 0) text += ": " + e.Message;
            return text;
        }

        /// <summary>
        /// 여러 스레드(통신·워크플로우·기록)에서 오는 줄을 섞이지 않게 쓴다.
        /// 형식: <c>HH:mm:ss.fff [장치] 수준: 내용</c>. 장치·수준은 없으면 뺀다.
        /// </summary>
        private sealed class Lines
        {
            private readonly TextWriter _output;
            private readonly object _gate = new object();

            public Lines(TextWriter output) => _output = output;

            public void Write(string? device, string? level, string text, DateTimeOffset? at = null)
            {
                var line = (at ?? DateTimeOffset.Now).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                           (device is null ? string.Empty : " [" + device + "]") +
                           " " + (level is null ? string.Empty : level + ": ") + text.Replace('\r', ' ').Replace('\n', ' ');
                lock (_gate)
                {
                    try
                    {
                        _output.WriteLine(line);
                        _output.Flush();
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                    {
                        // 출력이 닫혔어도(파이프가 끊기는 등) 장치는 계속 돌린다.
                    }
                }
            }
        }
    }
}
