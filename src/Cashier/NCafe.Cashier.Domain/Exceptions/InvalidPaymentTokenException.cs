using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class InvalidPaymentTokenException()
    : InvalidInputException($"A payment token of at most {PaymentToken.MaxLength} characters is required.");
