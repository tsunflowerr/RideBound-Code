using RideBound.Domain.Common;
using RideBound.Domain.Validation;

namespace RideBound.Domain.Tests.Validation;

public sealed class TravelTimeForecastRoundingTests
{
    [Fact]
    public void A_half_millisecond_arrival_rounds_up_like_the_emulator()
    {
        var forecast = new TravelTimeForecast([2.0, 1.0], 900_000);

        Assert.Equal(
            900_001,
            forecast.Arrive(new SimTime(0), new SimTime(0), new Duration(900_001)).Milliseconds);
    }
}
