using System.Globalization;

namespace Telescope.Simulator;

/// <summary>커맨드라인 옵션. PROTOCOL.md 2장(포트), 11.1장(--seed, --ccd-drift, --scenario) 기준.</summary>
public sealed record Options(int Port, int Seed, double CcdDrift, Scenario Scenario = Scenario.Normal)
{
    public static Options Parse(string[] args)
    {
        var port = 5000;
        int? seed = null;
        var drift = 0.02; // °C/s, ICD 11.1 기본값
        var scenario = Scenario.Normal;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port":
                    port = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--ccd-drift":
                    drift = double.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--scenario":
                    scenario = ParseScenario(Next(args, ref i));
                    break;
                default:
                    throw new ArgumentException($"알 수 없는 옵션: {args[i]}");
            }
        }

        // --seed를 안 주면 임의 시드를 쓰되, 시작 로그에 찍어서 나중에 재현할 수 있게 한다.
        return new Options(port, seed ?? Random.Shared.Next(), drift, scenario);
    }

    // Enum.Parse는 "1" 같은 숫자도 받으므로 쓰지 않는다.
    private static Scenario ParseScenario(string value) => value switch
    {
        "normal" => Scenario.Normal,
        "storm" => Scenario.Storm,
        "ccd-fault" => Scenario.CcdFault,
        _ => throw new ArgumentException($"알 수 없는 시나리오: {value} (normal, storm, ccd-fault 중 하나)"),
    };

    private static string Next(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"{args[i]} 뒤에 값이 필요합니다.");
        }

        return args[++i];
    }
}
