using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NexaGEM.Abstractions;
using NexaOps.Common.Wpf;

namespace NexaSimulator.Desktop
{
    /// <summary>
    /// <c>NexaSimulator.exe</c>의 명령줄 선택. 바로 가기나 스크립트가 호스트 창과 장비 창을 한 번에 띄울 때 쓴다
    /// (<c>tools\Start-SecsPair.ps1</c>이 이렇게 띄운다).
    /// </summary>
    public sealed class StartupOptions
    {
        public const string Usage =
            "사용법: NexaSimulator.exe [파일.smd] [--profile 이름] [--role host|equipment] [--mode active|passive]\n" +
            "                          [--address 주소] [--port 포트] [--device 번호] [--connect]\n" +
            "\n" +
            "  파일.smd       띄우면서 여는 SMD. 없으면 지난번에 열었던 파일.\n" +
            "  --profile 이름 창 배치와 연결 설정을 이름마다 따로 기억한다(예: host, equipment). 창 제목에 이름이 보인다.\n" +
            "  --role         역할: host 또는 equipment.\n" +
            "  --mode         접속 방식: active(먼저 붙는다) 또는 passive(기다린다).\n" +
            "  --address      Active면 붙을 주소, Passive면 받을 주소.\n" +
            "  --port         포트(1~65535).\n" +
            "  --device       Device ID(0~32767).\n" +
            "  --connect      띄우자마자 연결을 시작한다.";

        /// <summary>띄우면서 열 SMD. 없으면 null.</summary>
        public string? SmdPath { get; set; }

        /// <summary>창 배치와 연결 설정을 따로 기억할 이름. 없으면 기본 파일.</summary>
        public string? Profile { get; set; }

        public EquipmentRole? Role { get; set; }

        public ConnectionMode? Mode { get; set; }

        public string? Address { get; set; }

        public int? Port { get; set; }

        public int? DeviceId { get; set; }

        /// <summary>띄우자마자 연결을 시작한다.</summary>
        public bool Connect { get; set; }

        /// <summary>창 배치와 연결 설정을 기억하는 파일(%LOCALAPPDATA%\NexaSimulator\layout.txt 또는 layout-이름.txt).</summary>
        public string LayoutFile => Profile is null
            ? LayoutStore.FileFor(SimulatorProduct.Name)
            : Path.Combine(SimulatorProduct.DataFolder, "layout-" + Profile + ".txt");

        /// <summary>명령줄 인자(프로그램 이름을 뺀 것)를 읽는다. 틀리면 이유를 담은 <see cref="ArgumentException"/>.</summary>
        public static StartupOptions Parse(IReadOnlyList<string> args)
        {
            if (args is null) throw new ArgumentNullException(nameof(args));
            var options = new StartupOptions();
            string Value(ref int index, string option, string example)
            {
                if (index + 1 >= args.Count) throw new ArgumentException(option + " 뒤에 값을 적는다(예: " + option + " " + example + ").");
                return args[++index];
            }

            int Whole(string text, string option, int min, int max)
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
                    throw new ArgumentException(option + " '" + text + "'는 " + min.ToString(CultureInfo.InvariantCulture) + "~" + max.ToString(CultureInfo.InvariantCulture) + " 안의 수가 아니다.");
                return value;
            }

            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--profile":
                    {
                        var name = Value(ref i, arg, "host").Trim();
                        if (name.Length == 0 || name.Length > 40 || !name.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
                            throw new ArgumentException("--profile '" + name + "'는 글자·숫자·-·_만 쓴 40자 이하의 이름이 아니다.");
                        options.Profile = name;
                        break;
                    }

                    case "--role":
                    {
                        var role = Value(ref i, arg, "host").ToLowerInvariant();
                        if (role != "host" && role != "equipment") throw new ArgumentException("--role은 host 또는 equipment다('" + args[i] + "').");
                        options.Role = role == "host" ? EquipmentRole.Host : EquipmentRole.Equipment;
                        break;
                    }

                    case "--mode":
                    {
                        var mode = Value(ref i, arg, "active").ToLowerInvariant();
                        if (mode != "active" && mode != "passive") throw new ArgumentException("--mode는 active 또는 passive다('" + args[i] + "').");
                        options.Mode = mode == "active" ? ConnectionMode.Active : ConnectionMode.Passive;
                        break;
                    }

                    case "--address":
                        options.Address = Value(ref i, arg, "127.0.0.1").Trim();
                        if (options.Address.Length == 0) throw new ArgumentException("--address가 비었다.");
                        break;
                    case "--port":
                        options.Port = Whole(Value(ref i, arg, "5000"), arg, 1, 65535);
                        break;
                    case "--device":
                        options.DeviceId = Whole(Value(ref i, arg, "0"), arg, 0, 32767);
                        break;
                    case "--connect":
                        options.Connect = true;
                        break;
                    default:
                        if (arg.StartsWith("-", StringComparison.Ordinal)) throw new ArgumentException("알 수 없는 옵션 '" + arg + "'.");
                        if (string.IsNullOrWhiteSpace(arg)) break;
                        if (options.SmdPath != null) throw new ArgumentException("SMD 파일은 하나만 준다('" + options.SmdPath + "', '" + arg + "').");
                        options.SmdPath = arg;
                        break;
                }
            }

            return options;
        }

        /// <summary>명령줄로 준 연결 설정을 창이 읽는 배치에 적는다(창은 이 값으로 칸을 채우고, 닫을 때 그대로 기억한다).</summary>
        public void ApplyTo(LayoutStore layout)
        {
            if (layout is null) throw new ArgumentNullException(nameof(layout));
            if (Role is EquipmentRole role) layout["secs.role"] = role == EquipmentRole.Host ? "host" : "equipment";
            if (Mode is ConnectionMode mode) layout["secs.mode"] = mode == ConnectionMode.Active ? "active" : "passive";
            if (Address != null) layout["secs.address"] = Address;
            if (Port is int port) layout["secs.port"] = port.ToString(CultureInfo.InvariantCulture);
            if (DeviceId is int device) layout["secs.device"] = device.ToString(CultureInfo.InvariantCulture);
        }
    }
}
