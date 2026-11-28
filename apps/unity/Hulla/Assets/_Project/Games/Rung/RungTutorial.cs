using System.Collections.Generic;
using Hulla.Application.Tutorial;
using Hulla.Presentation.Text;

namespace Hulla.Games.Rung
{
    /// <summary>
    /// The six scripted moments of the Rung tutorial (Rung design 9), in Double Sar with spades as the
    /// rung: you (seat 0), Sara, Bilal and Noor in play order (RG3), so Bilal sits opposite and is your
    /// partner (RG1). Each step is a legal moment of a deal: every seat holds thirteen cards less the
    /// tricks already played, everyone follows suit when they can (RG11) and the winners are right (RG12).
    /// </summary>
    public static class RungTutorial
    {
        private static string[] Table => new[]
        {
            Strings.Text("tutorial.player_you"),
            Strings.Text("tutorial.player_sara"),
            Strings.Text("tutorial.player_bilal"),
            Strings.Text("tutorial.player_noor"),
        };

        public static IReadOnlyList<RungTutorialStep> Steps() => new[]
        {
            // RG6, RG8: the call from five cards, then the rest of the deal.
            new RungTutorialStep(
                "rung-call",
                Table,
                new[] { "AS", "KS", "9S", "7H", "4D" },
                null,
                0,
                new long[] { 0, 0 },
                new[]
                {
                    RungBeat.Coach(RungTutorialText.Step1),
                    RungBeat.Call(RungTutorialText.Step1Hint, 'S', new[] { "AS", "KS", "9S", "5S", "QH", "7H", "3H", "JD", "8D", "4D", "TC", "6C", "2C" }),
                },
                RungTutorialText.Step1Done),
            // RG11, RG12: follow the led suit; with no rung played its highest card wins.
            new RungTutorialStep(
                "rung-follow",
                Table,
                new[] { "QH", "4H", "8S", "JC", "6D" },
                'S',
                3,
                new long[] { 4, 4 },
                new[]
                {
                    RungBeat.Play(3, "9H"),
                    RungBeat.Coach(RungTutorialText.Step2),
                    RungBeat.Mine(RungTutorialText.Step2Hint, suit: 'H'),
                    RungBeat.Play(1, "KH"),
                    RungBeat.Play(2, "5H"),
                    RungBeat.Won(1),
                },
                RungTutorialText.Step2Done),
            // RG11, RG12: the kaat. No card of the led suit, so a rung may be played, and the highest rung wins.
            new RungTutorialStep(
                "rung-kaat",
                Table,
                new[] { "6S", "QC", "9C", "8H", "4H" },
                'S',
                1,
                new long[] { 3, 5 },
                new[]
                {
                    RungBeat.Play(1, "AD"),
                    RungBeat.Play(2, "3D"),
                    RungBeat.Play(3, "7D"),
                    RungBeat.Coach(RungTutorialText.Step3),
                    RungBeat.Mine(RungTutorialText.Step3Hint, legal: new[] { "6S" }),
                    RungBeat.Won(0),
                },
                RungTutorialText.Step3Done),
            // RG1, RG13: partners. The partner is winning, so a low card goes and the partner leads next.
            new RungTutorialStep(
                "rung-partner",
                Table,
                new[] { "JS", "9H", "KC", "3C", "5D" },
                'S',
                2,
                new long[] { 4, 4 },
                new[]
                {
                    RungBeat.Play(2, "AC"),
                    RungBeat.Play(3, "8C"),
                    RungBeat.Coach(RungTutorialText.Step4),
                    RungBeat.Mine(RungTutorialText.Step4Hint, legal: new[] { "3C" }),
                    RungBeat.Play(1, "6C"),
                    RungBeat.Won(2),
                },
                RungTutorialText.Step4Done),
            // RG16, RG17: a won trick lies in the pile; the same player winning the next one takes both.
            new RungTutorialStep(
                "rung-pile",
                Table,
                new[] { "KS", "AH", "9C", "4C", "8D", "5D" },
                'S',
                0,
                new long[] { 3, 4 },
                new[]
                {
                    RungBeat.Coach(RungTutorialText.Step5),
                    RungBeat.Mine(RungTutorialText.Step5Hint, legal: new[] { "AH" }),
                    RungBeat.Play(1, "7H"),
                    RungBeat.Play(2, "2H"),
                    RungBeat.Play(3, "9H"),
                    RungBeat.Won(0),
                    RungBeat.Coach(RungTutorialText.Step5Again),
                    RungBeat.Mine(RungTutorialText.Step5AgainHint, legal: new[] { "KS" }),
                    RungBeat.Play(1, "4S"),
                    RungBeat.Play(2, "3S"),
                    RungBeat.Play(3, "8S"),
                    RungBeat.Won(0, takes: true),
                },
                RungTutorialText.Step5Done),
            // RG24, RG25: the take that brings the count to seven wins the deal. The result is not shown: it pays rewards.
            new RungTutorialStep(
                "rung-seven",
                Table,
                new[] { "AS", "2H", "6C", "7D" },
                'S',
                0,
                new long[] { 5, 3 },
                new[]
                {
                    RungBeat.Coach(RungTutorialText.Step6),
                    RungBeat.Mine(RungTutorialText.Step6Hint, legal: new[] { "AS" }),
                    RungBeat.Play(1, "9S"),
                    RungBeat.Play(2, "5S"),
                    RungBeat.Play(3, "JS"),
                    RungBeat.Won(0, takes: true),
                },
                RungTutorialText.Step6Done,
                pile: 1,
                runSeat: 0),
        };
    }
}
