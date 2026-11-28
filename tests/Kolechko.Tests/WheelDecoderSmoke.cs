using Kolechko;

internal static class WheelDecoderSmoke
{
    public static void Check()
    {
        foreach (bool pad in new[] { false, true })
        {
            var reports = new RingReports();
            long time = 0;
            void Step(string hex, string? expected)
            {
                byte[] packet = Convert.FromHexString(hex);
                if (pad) Array.Resize(ref packet, 64); // Windows collection framing.
                string? actual = reports.Decode(packet, ++time);
                if (actual != expected)
                    throw new InvalidOperationException($"Wheel report {hex}: expected '{expected}', got '{actual}'.");
            }

            // Wheel reports from the JX-11: 450 → 470 → 490 away, 490 → 460 toward.
            Step("010fef211c", null);
            Step("010fef611d", "wheelUp");
            Step("010fefa11e", "wheelUp");
            Step("010fefa11e", null);
            Step("010fefc11c", "wheelDown");
            Step("010fefe11c", null); // 462, jitter.
            Step("020080", "right");
            Step("020000", null);
            Step("010fefa11e", "wheelUp"); // Consumer button left wheel baseline intact.

            Step("0107f40119", null);
            Step("0100f40119", "round");
            Step("010fefa11e", null);    // First wheel sample after touch only sets baseline.
            Step("010fef1100", null);    // 1, large coordinate jump.
            Step("010fef5101", "wheelUp"); // 21.

            // Touchscreen-mode notches from the same ring. One action on the
            // first release even when the device repeats it with flag 00.
            foreach (string hex in "0100f4c126 0107f4c126 0107f4e124 0107f40123 0107f42121 0107f4611d 0107f40100".Split(' '))
                Step(hex, null);
            Step("0102f4611d", "wheelDown");
            Step("0100f4611d", null);
            foreach (string hex in "0100f4e115 0107f4e115 0107f4c117 0107f4a119 0107f4811b 0107f4611d 0107f42121 0107f4014b".Split(' '))
                Step(hex, null);
            Step("0100f42121", "wheelUp");

            // Neither an isolated edge coordinate nor a gesture wandering
            // out of the wheel's fixed column counts as a notch.
            Step("0107f4e115", null);
            Step("0107f4014b", null);
            Step("0100f42121", null);
            Step("0107f4e115", null);
            Step("0107f52121", null);
            Step("0107f42121", null);
            Step("0100f42121", null);
        }
    }
}
