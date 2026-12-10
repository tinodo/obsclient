namespace OBSStudioClient.Tests.Conformance
{
    using OBSStudioClient.Classes;
    using OBSStudioClient.Enums;
    using OBSStudioClient.Messages;
    using System.Reflection;

    /// <summary>
    /// Checks the shape of what the client offers against the protocol: that every member of a request, a response and an event holds the
    /// kind of value that the protocol documents (a string, a number, a boolean, an object or an array), and that an argument of a request
    /// can be left out (the parameter accepts null and has a default value) exactly when the protocol makes its field optional.
    /// <see cref="ProtocolCoverageTests"/> checks that the names are there; this checks what they are.
    /// </summary>
    /// <remarks>
    /// The members are generated from the same protocol definition that the snapshot is written from, so this is a check of the generator and
    /// of the decisions of the overlay (which give a field a C# type by its name, and widen what can be null) against the protocol itself, not
    /// of the protocol. The tests that send and receive every request and event show that a value of the documented type can be written and
    /// read; they cannot show that a parameter is optional. The protocol marks no field of a response or of an event as optional (it says
    /// "null if" in the description), so that is not checked. Where the client differs on purpose, a <c>Decision</c> names the one difference that
    /// it allows for a parameter, and why; it allows nothing else of that parameter, and a test fails when it is not needed any more.
    /// </remarks>
    public class ProtocolShapeTests
    {
        // Parameters that the client adds to a request, and that the protocol has no field for.
        private static readonly HashSet<string> ClientParameters = new(StringComparer.Ordinal) { "cancellationToken" };

        // Where the client differs from the shape of the protocol on purpose: the request, the parameter, the one difference that is allowed for it, and why. A decision
        // allows nothing else of that parameter (the kind of value is still checked, say), and it has to be needed: EveryDecision_IsStillNeeded fails when the difference is
        // not there any more, in the method or in the batch builder, so an exemption cannot outlive its reason.
        private static readonly IReadOnlyList<Decision> Decisions =
        [
            // Fields to which obs-websocket gives a meaning for null (the request removes the value): the client always sends them, null as null, and the parameter
            // accepts null without a default (request_nulls in overlay.toml).
            new("SetProfileParameter", "parameterValue", Difference.RequiredButNullable, "the protocol says the field is required, but a null deletes the parameter, so the parameter accepts one and the client sends it"),
            new("SetSceneSceneTransitionOverride", "transitionDuration", Difference.OptionalButNoDefault, "a null removes the override of the scene, so a caller says what the scene gets: the argument is given, and null is a value"),
            new("SetSceneSceneTransitionOverride", "transitionName", Difference.OptionalButNoDefault, "a null removes the override of the scene, so a caller says what the scene gets: the argument is given, and null is a value"),

            // Written by hand (ObsClient_ManualRequests.cs, RequestBatchMessage_ManualRequests.cs).
            new("TriggerHotkeyByKeySequence", "keyId", Difference.OptionalButNoDefault, "the methods take both arguments, and a null stands for none"),
            new("TriggerHotkeyByKeySequence", "keyModifier", Difference.NoField, "the methods take the flags of one enum (KeyModifier) for the object keyModifiers"),
            new("Sleep", "sleepMillis", Difference.OptionalButNoDefault, "the builder takes both arguments and refuses both or none, so exactly one of them is null"),
            new("Sleep", "sleepFrames", Difference.OptionalButNoDefault, "the builder takes both arguments and refuses both or none, so exactly one of them is null"),
        ];

        /// <summary>The ways in which a parameter of the client can differ from the field of the protocol that it is for.</summary>
        private enum Difference
        {
            /// <summary>The parameter has no field of that name in the protocol.</summary>
            NoField,

            /// <summary>The parameter identifies an object by name or by UUID, but the protocol has no field for one of the two.</summary>
            ReferenceFieldMissing,

            /// <summary>The type of the parameter cannot hold the kind of value that the protocol documents.</summary>
            WrongKind,

            /// <summary>The protocol makes the field optional, but the parameter does not accept null.</summary>
            OptionalButNotNullable,

            /// <summary>The protocol makes the field optional, but the argument cannot be left out: the parameter has no default value.</summary>
            OptionalButNoDefault,

            /// <summary>The protocol makes the field required, but the parameter accepts null.</summary>
            RequiredButNullable,

            /// <summary>The protocol makes the field required, but the argument can be left out: the parameter has a default value.</summary>
            RequiredButHasDefault,
        }

        private sealed record ParameterDifference(string Parameter, Difference Kind, string Message);

        private sealed record Decision(string Request, string Parameter, Difference Allowed, string Reason);

        [Fact]
        public void EveryDecision_IsStillNeeded()
        {
            var problems = FindStaleDecisions(Decisions, ProtocolSnapshot.Current.Requests, SignaturesOf).ToList();

            ConformanceAssert.NoProblems(problems, "The Decisions of ProtocolShapeTests have entries that are not needed any more:");
        }

        [Fact]
        public void EveryResponseMember_HoldsTheKindOfValueThatTheProtocolDocuments()
        {
            var protocol = ProtocolSnapshot.Current;
            var responseTypes = Registries.ReadTypeMap<RequestType>(typeof(RequestResponseMessage));
            var problems = new List<string>();

            foreach (var (name, request) in protocol.Requests.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (Enum.TryParse<RequestType>(name, out var requestType) && responseTypes.TryGetValue(requestType, out var responseType))
                {
                    problems.AddRange(CheckMembers($"{name} (response)", responseType, request.ResponseFields));
                }
            }

            ConformanceAssert.NoProblems(problems, $"The responses of the client do not hold what obs-websocket {protocol.Version} documents:");
        }

        [Fact]
        public void EveryEventMember_HoldsTheKindOfValueThatTheProtocolDocuments()
        {
            var protocol = ProtocolSnapshot.Current;
            var argumentTypes = Registries.ReadTypeMap<EventType>(typeof(EventMessage));
            var problems = new List<string>();

            foreach (var (name, fields) in protocol.Events.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (Enum.TryParse<EventType>(name, out var eventType) && argumentTypes.TryGetValue(eventType, out var argumentType))
                {
                    problems.AddRange(CheckMembers($"{name} (event)", argumentType, fields));
                }
            }

            ConformanceAssert.NoProblems(problems, $"The events of the client do not hold what obs-websocket {protocol.Version} documents:");
        }

        [Fact]
        public void EveryRequestMethod_TakesWhatTheProtocolDocuments_AndLeavesOutWhatIsOptional()
        {
            var protocol = ProtocolSnapshot.Current;
            var problems = new List<string>();

            foreach (var method in typeof(ObsClient).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => typeof(Task).IsAssignableFrom(method.ReturnType) && protocol.Requests.ContainsKey(method.Name))
                .OrderBy(method => method.Name, StringComparer.Ordinal))
            {
                problems.AddRange(CheckParameters(ArgumentFactory.Describe(method), method.Name, protocol.Requests[method.Name], method, Decisions));
            }

            ConformanceAssert.NoProblems(problems, $"The request methods of ObsClient do not take what obs-websocket {protocol.Version} documents:");
        }

        [Fact]
        public void EveryBatchBuilder_TakesWhatTheProtocolDocuments_AndLeavesOutWhatIsOptional()
        {
            var protocol = ProtocolSnapshot.Current;
            var problems = new List<string>();

            foreach (var builder in typeof(RequestBatchMessage).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name.StartsWith("Add", StringComparison.Ordinal) && method.Name.EndsWith("Request", StringComparison.Ordinal))
                .OrderBy(method => method.Name, StringComparer.Ordinal))
            {
                if (protocol.Requests.TryGetValue(builder.Name[3..^7], out var request))
                {
                    problems.AddRange(CheckParameters(ArgumentFactory.Describe(builder), builder.Name[3..^7], request, builder, Decisions));
                }
            }

            ConformanceAssert.NoProblems(problems, $"The batch builders of RequestBatchMessage do not take what obs-websocket {protocol.Version} documents:");
        }

        [Theory]
        [InlineData("String", typeof(string), true)]
        [InlineData("String", typeof(Guid), true)]
        [InlineData("String", typeof(RequestType), true)]
        [InlineData("String", typeof(int), false)]
        [InlineData("String", typeof(bool), false)]
        [InlineData("Number", typeof(int), true)]
        [InlineData("Number", typeof(long?), true)]
        [InlineData("Number", typeof(float), true)]
        [InlineData("Number", typeof(RequestType), true)]
        [InlineData("Number", typeof(string), false)]
        [InlineData("Number", typeof(bool), false)]
        [InlineData("Boolean", typeof(bool?), true)]
        [InlineData("Boolean", typeof(int), false)]
        [InlineData("Boolean", typeof(string), false)]
        [InlineData("Object", typeof(System.Text.Json.JsonElement), true)]
        [InlineData("Object", typeof(Dictionary<string, object>), true)]
        [InlineData("Object", typeof(object), true)]
        [InlineData("Object", typeof(string), false)]
        [InlineData("Object", typeof(string[]), false)]
        [InlineData("Object", typeof(int), false)]
        [InlineData("Array<String>", typeof(string[]), true)]
        [InlineData("Array<String>", typeof(Guid[]), true)]
        [InlineData("Array<String>", typeof(int[]), false)]
        [InlineData("Array<String>", typeof(string), false)]
        [InlineData("Array<Object>", typeof(System.Text.Json.JsonElement[]), true)]
        [InlineData("Array<Object>", typeof(List<Dictionary<string, object>>), true)]
        [InlineData("Array<Object>", typeof(string[]), false)]
        [InlineData("Array", typeof(string[]), true)]
        [InlineData("Array", typeof(string), false)]
        [InlineData("Any", typeof(object), true)]
        [InlineData("Any", typeof(int), true)]
        [InlineData("Number", typeof(decimal), true)]
        [InlineData("Number", typeof(DateTime), false)]
        [InlineData("String", typeof(DateTime), false)]
        [InlineData("Object", typeof(decimal), false)]
        [InlineData("Object", typeof(DateTime), false)]
        [InlineData("Object", typeof(DateTimeOffset), false)]
        [InlineData("Object", typeof(TimeSpan), false)]
        [InlineData("Object", typeof(Uri), false)]
        [InlineData("Object", typeof(Guid), false)]
        [InlineData("Object", typeof(char), false)]
        [InlineData("Object", typeof(DayOfWeek), false)]
        [InlineData("Array<Object>", typeof(decimal[]), false)]
        public void KindMatches_SaysWhetherATypeCanHoldWhatTheProtocolDocuments(string protocolType, Type type, bool expected)
        {
            Assert.Equal(expected, KindMatches(protocolType, type));
        }

        [Fact]
        public void TheParameterCheck_ReportsEveryWayInWhichAParameterDiffersFromTheProtocol()
        {
            var request = new ProtocolRequest(
                [
                    new("fine", "String", false),
                    new("wrongKind", "Number", false),
                    new("requiredButNullable", "Boolean", false),
                    new("optionalButNoDefault", "Number", true),
                    new("optionalButNotNullable", "String", true),
                    new("requiredButDefault", "String", false),
                    new("canBeLeftOut", "Number", true),
                    new("list", "Array<String>", true),
                ],
                []);

            var method = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticRequest), BindingFlags.NonPublic | BindingFlags.Static)!;
            var actual = FindDifferences(request, method).Select(difference => $"{difference.Parameter}: {difference.Kind}").OrderBy(text => text, StringComparer.Ordinal).ToArray();

            // A nullable parameter without a default is what the old check took for one that can be left out: it is a difference of its own now. A parameter that does not accept null
            // and has no default differs in two ways, and both are reported.
            var expected = new[]
            {
                "notInProtocol: NoField",
                "optionalButNoDefault: OptionalButNoDefault",
                "optionalButNotNullable: OptionalButNoDefault",
                "optionalButNotNullable: OptionalButNotNullable",
                "requiredButDefault: RequiredButHasDefault",
                "requiredButNullable: RequiredButNullable",
                "wrongKind: WrongKind",
            };
            Assert.Equal(expected.OrderBy(text => text, StringComparer.Ordinal).ToArray(), actual);
        }

        [Fact]
        public void TheParameterCheck_NeedsBothFieldsOfAnObjectThatIsIdentifiedByNameOrByUuid()
        {
            var method = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticReference), BindingFlags.NonPublic | BindingFlags.Static)!;
            var both = new ProtocolRequest([new("sceneName", "String", true), new("sceneUuid", "String", true)], []);
            var onlyName = new ProtocolRequest([new("sceneName", "String", true)], []);

            Assert.Empty(FindDifferences(both, method));
            Assert.Equal(Difference.ReferenceFieldMissing, Assert.Single(FindDifferences(onlyName, method)).Kind);
        }

        [Fact]
        public void ADecision_AllowsOnlyTheDifferenceThatItNames()
        {
            // A required field that the parameter takes as a nullable number: two differences, of which one is allowed.
            var request = new ProtocolRequest([new("value", "String", false)], []);
            var method = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticNullableNumber), BindingFlags.NonPublic | BindingFlags.Static)!;
            var allowed = new List<Decision> { new("Synthetic", "value", Difference.RequiredButNullable, "a reason") };

            var problem = Assert.Single(CheckParameters("Synthetic", "Synthetic", request, method, allowed));
            Assert.Contains("'value' is String in the protocol, but the parameter is a Int32?", problem, StringComparison.Ordinal);

            Assert.Equal(2, CheckParameters("Synthetic", "Synthetic", request, method, []).Count());
            Assert.Equal(2, CheckParameters("Synthetic", "Synthetic", request, method, [new("Other", "value", Difference.RequiredButNullable, "a reason")]).Count());
            Assert.Equal(2, CheckParameters("Synthetic", "Synthetic", request, method, [new("Synthetic", "other", Difference.RequiredButNullable, "a reason")]).Count());
            Assert.Equal(2, CheckParameters("Synthetic", "Synthetic", request, method, [new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")]).Count());

            // A parameter that does not accept null and cannot be left out differs in two ways: a decision for one of them keeps the other reported.
            var optional = new ProtocolRequest([new("value", "String", true)], []);
            var neither = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticNeitherNullNorDefault), BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(2, CheckParameters("Synthetic", "Synthetic", optional, neither, []).Count());
            Assert.Contains("does not accept null", Assert.Single(CheckParameters("Synthetic", "Synthetic", optional, neither, [new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")])), StringComparison.Ordinal);
            Assert.Contains("cannot be left out", Assert.Single(CheckParameters("Synthetic", "Synthetic", optional, neither, [new("Synthetic", "value", Difference.OptionalButNotNullable, "a reason")])), StringComparison.Ordinal);
            Assert.Empty(CheckParameters("Synthetic", "Synthetic", optional, neither, [new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason"), new("Synthetic", "value", Difference.OptionalButNotNullable, "a reason")]));
        }

        [Fact]
        public void ADecision_IsReportedWhenTheDifferenceItAllowsIsNotThereAnyMore()
        {
            var optional = new Dictionary<string, ProtocolRequest> { ["Synthetic"] = new([new("value", "String", true)], []) };
            var withDefault = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticOptionalWithDefault), BindingFlags.NonPublic | BindingFlags.Static)!;
            var withoutDefault = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticOptionalWithoutDefault), BindingFlags.NonPublic | BindingFlags.Static)!;
            var otherParameter = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticOtherParameter), BindingFlags.NonPublic | BindingFlags.Static)!;

            // The difference is there: the decision is needed.
            Assert.Empty(FindStaleDecisions([new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [withoutDefault]));

            // The parameter got a default value: the decision is not needed any more.
            Assert.Contains("any more", Assert.Single(FindStaleDecisions([new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [withDefault])), StringComparison.Ordinal);

            // The protocol made the field optional that the decision allowed to be required but nullable: the exemption would stay on, and is reported.
            Assert.Contains("any more", Assert.Single(FindStaleDecisions([new("Synthetic", "value", Difference.RequiredButNullable, "a reason")], optional, _ => [withoutDefault])), StringComparison.Ordinal);

            // Needed in the method and no more in the batch builder: reported for the builder.
            var report = Assert.Single(FindStaleDecisions([new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [withoutDefault, withDefault]));
            Assert.Contains(nameof(SyntheticOptionalWithDefault), report, StringComparison.Ordinal);

            // A parameter that is gone, a request that is gone, and a request that nothing sends.
            Assert.Contains("no such parameter", Assert.Single(FindStaleDecisions([new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [otherParameter])), StringComparison.Ordinal);
            Assert.Contains("no such request", Assert.Single(FindStaleDecisions([new("Gone", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [withoutDefault])), StringComparison.Ordinal);
            Assert.Contains("no method or batch builder", Assert.Single(FindStaleDecisions([new("Synthetic", "value", Difference.OptionalButNoDefault, "a reason")], optional, _ => [])), StringComparison.Ordinal);
        }

        [Fact]
        public void TheMemberCheck_ReportsWhatDiffersFromTheProtocol()
        {
            var fields = new List<ProtocolField>
            {
                new("name", "String", false),
                new("count", "Number", false),
                new("flag", "Boolean", false),
                new("missing", "String", false),
                new("money", "Object", false),
                new("moment", "Object", false),
            };

            var problems = CheckMembers("Synthetic", typeof(SyntheticResponse), fields).ToList();

            // A member that is missing is the business of the coverage tests, not of this one.
            Assert.Contains(problems, problem => problem.Contains("'count' is Number in the protocol, but SyntheticResponse.Count is a String", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'flag' is Boolean in the protocol, but SyntheticResponse.Flag is a Int32", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'money' is Object in the protocol, but SyntheticResponse.Money is a Decimal", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'moment' is Object in the protocol, but SyntheticResponse.Moment is a DateTime", StringComparison.Ordinal));
            Assert.Equal(4, problems.Count);
        }

        private static void SyntheticRequest(
            string fine,
            string wrongKind,
            bool? requiredButNullable,
            int notInProtocol,
            int? optionalButNoDefault,
            string optionalButNotNullable,
            string requiredButDefault = "x",
            int? canBeLeftOut = null,
            string[]? list = null,
            CancellationToken cancellationToken = default)
        {
        }

        private static void SyntheticReference(SceneRef scene)
        {
        }

        private static void SyntheticNullableNumber(int? value)
        {
        }

        private static void SyntheticNeitherNullNorDefault(string value)
        {
        }

        private static void SyntheticOptionalWithDefault(string? value = null)
        {
        }

        private static void SyntheticOptionalWithoutDefault(string? value)
        {
        }

        private static void SyntheticOtherParameter(string other)
        {
        }

        private sealed class SyntheticResponse(string name, string count, int flag, decimal money, DateTime moment)
        {
            public string Name { get; } = name;

            public string Count { get; } = count;

            public int Flag { get; } = flag;

            public decimal Money { get; } = money;

            public DateTime Moment { get; } = moment;
        }

        private static IEnumerable<string> CheckMembers(string subject, Type type, IReadOnlyList<ProtocolField> fields)
        {
            var properties = JsonNames.Properties(type);
            foreach (var field in fields)
            {
                // A member that is missing is the business of the coverage tests.
                if (properties.TryGetValue(field.Name, out var property) && !KindMatches(field.Type, property.PropertyType))
                {
                    yield return $"{subject}: '{field.Name}' is {field.Type} in the protocol, but {type.Name}.{property.Name} is a {FriendlyName(property.PropertyType)}";
                }
            }
        }

        private static IEnumerable<string> CheckParameters(string subject, string requestName, ProtocolRequest request, MethodInfo method, IReadOnlyList<Decision> decisions)
        {
            foreach (var difference in FindDifferences(request, method))
            {
                // A decision allows the one difference that it names, and nothing else of that parameter.
                if (!decisions.Any(decision => decision.Request == requestName && decision.Parameter == difference.Parameter && decision.Allowed == difference.Kind))
                {
                    yield return $"{subject}: {difference.Message}";
                }
            }
        }

        /// <summary>
        /// Returns how the parameters of <paramref name="method"/> differ from the fields of <paramref name="request"/>, with no exemption. A field that the protocol makes optional
        /// has to be a parameter that accepts null and that has a default value (so that the argument can be left out); a field that it makes required, a parameter that does neither.
        /// </summary>
        private static IEnumerable<ParameterDifference> FindDifferences(ProtocolRequest request, MethodInfo method)
        {
            var fields = request.RequestFields.ToDictionary(field => field.Name, StringComparer.Ordinal);
            var nullability = new NullabilityInfoContext();

            foreach (var parameter in method.GetParameters().Where(parameter => !ClientParameters.Contains(parameter.Name!)))
            {
                var underlying = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
                var name = parameter.Name!;

                if (ArgumentFactory.IsRef(underlying))
                {
                    // One parameter for the pair of fields that identify an object by its name or by its UUID. The protocol makes both optional (that one of them has to be
                    // there is only said in prose), so whether the parameter can be left out is not a matter of those fields: only that both exist is checked.
                    foreach (var suffix in new[] { "Name", "Uuid" }.Where(suffix => !fields.ContainsKey(name + suffix)))
                    {
                        yield return new(name, Difference.ReferenceFieldMissing, $"the parameter '{name}' identifies an object, but the protocol has no field '{name}{suffix}'");
                    }

                    continue;
                }

                if (!fields.TryGetValue(name, out var field))
                {
                    yield return new(name, Difference.NoField, $"the parameter '{name}' has no field in the protocol");
                    continue;
                }

                if (!KindMatches(field.Type, underlying))
                {
                    yield return new(name, Difference.WrongKind, $"'{name}' is {field.Type} in the protocol, but the parameter is a {FriendlyName(parameter.ParameterType)}");
                }

                var acceptsNull = parameter.ParameterType.IsValueType
                    ? Nullable.GetUnderlyingType(parameter.ParameterType) is not null
                    : nullability.Create(parameter).WriteState == NullabilityState.Nullable;
                var canBeLeftOut = parameter.HasDefaultValue;

                if (field.Optional)
                {
                    // Independent of each other: a parameter that does not accept null and cannot be left out either differs in both ways, and a decision allows one of them only.
                    if (!acceptsNull)
                    {
                        yield return new(name, Difference.OptionalButNotNullable, $"'{name}' is optional in the protocol, but the parameter does not accept null");
                    }

                    if (!canBeLeftOut)
                    {
                        yield return new(name, Difference.OptionalButNoDefault, $"'{name}' is optional in the protocol, but the argument cannot be left out (the parameter has no default value)");
                    }
                }
                else
                {
                    if (acceptsNull)
                    {
                        yield return new(name, Difference.RequiredButNullable, $"'{name}' is required in the protocol, but the parameter accepts null");
                    }

                    if (canBeLeftOut)
                    {
                        yield return new(name, Difference.RequiredButHasDefault, $"'{name}' is required in the protocol, but the argument can be left out (the parameter has a default value)");
                    }
                }
            }
        }

        // The request method of ObsClient, and the builder of RequestBatchMessage, that make a request: the shape is checked in both.
        private static IReadOnlyList<MethodInfo> SignaturesOf(string request)
        {
            var methods = typeof(ObsClient).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == request && typeof(Task).IsAssignableFrom(method.ReturnType));
            var builders = typeof(RequestBatchMessage).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == $"Add{request}Request");

            return methods.Concat(builders).ToList();
        }

        /// <summary>Returns the decisions that are not needed: the difference that one allows is not there (any more) in a method or a batch builder of its request.</summary>
        private static IEnumerable<string> FindStaleDecisions(IReadOnlyList<Decision> decisions, IReadOnlyDictionary<string, ProtocolRequest> requests, Func<string, IReadOnlyList<MethodInfo>> signaturesOf)
        {
            foreach (var decision in decisions)
            {
                var subject = $"{decision.Request}.{decision.Parameter} ({decision.Allowed})";
                if (!requests.TryGetValue(decision.Request, out var request))
                {
                    yield return $"{subject}: the protocol has no such request, so the decision can go";
                    continue;
                }

                var signatures = signaturesOf(decision.Request);
                if (signatures.Count == 0)
                {
                    yield return $"{subject}: there is no method or batch builder for the request, so the decision can go";
                    continue;
                }

                foreach (var signature in signatures)
                {
                    if (signature.GetParameters().All(parameter => parameter.Name != decision.Parameter))
                    {
                        yield return $"{subject}: {ArgumentFactory.Describe(signature)} has no such parameter, so the decision can go";
                    }
                    else if (!FindDifferences(request, signature).Any(difference => difference.Parameter == decision.Parameter && difference.Kind == decision.Allowed))
                    {
                        yield return $"{subject}: the parameter of {ArgumentFactory.Describe(signature)} does not differ from the protocol in that way any more, so the decision can go";
                    }
                }
            }
        }

        /// <summary>Returns whether a member of <paramref name="clrType"/> can hold a value of the type that the protocol documents.</summary>
        internal static bool KindMatches(string protocolType, Type clrType)
        {
            var type = Nullable.GetUnderlyingType(clrType) ?? clrType;

            if (protocolType == "Any")
            {
                return true;
            }

            if (protocolType.StartsWith("Array", StringComparison.Ordinal))
            {
                var element = ElementTypeOf(type);
                var elementProtocolType = protocolType.StartsWith("Array<", StringComparison.Ordinal) ? protocolType[6..^1] : "Any";
                return element is not null && KindMatches(elementProtocolType, element);
            }

            return protocolType switch
            {
                "String" => type == typeof(string) || type == typeof(Guid) || type.IsEnum,
                "Number" => type.IsEnum || Type.GetTypeCode(type) is TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
                    or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal,
                "Boolean" => type == typeof(bool),
                "Object" => !IsScalar(type) && ElementTypeOf(type) is null,
                _ => throw new NotSupportedException($"The protocol type '{protocolType}' is not known to {nameof(ProtocolShapeTests)}; add it."),
            };
        }

        // A type that JSON has as a string, a number or a boolean, and not as an object: the ones that the framework serializes that way as well as the primitives
        // (a decimal, a DateTime or a Guid has no members that an object would have).
        private static bool IsScalar(Type type)
        {
            return type.IsPrimitive || type.IsEnum || Type.GetTypeCode(type) != TypeCode.Object || ScalarStructs.Contains(type);
        }

        private static readonly HashSet<Type> ScalarStructs =
        [
            typeof(Guid), typeof(DateTimeOffset), typeof(TimeSpan), typeof(DateOnly), typeof(TimeOnly), typeof(Uri), typeof(Version), typeof(Half), typeof(Int128), typeof(UInt128),
        ];

        private static bool IsDictionary(Type type) =>
            type.GetInterfaces().Append(type).Any(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>));

        private static Type? ElementTypeOf(Type type)
        {
            if (type == typeof(string) || IsDictionary(type))
            {
                return null;
            }

            if (type.IsArray)
            {
                return type.GetElementType();
            }

            return type.GetInterfaces().Append(type)
                .Where(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                .Select(candidate => candidate.GetGenericArguments()[0])
                .FirstOrDefault();
        }

        private static string FriendlyName(Type type)
        {
            var underlying = Nullable.GetUnderlyingType(type);
            return underlying is not null ? underlying.Name + "?" : type.Name;
        }
    }
}
