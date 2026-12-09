namespace OBSStudioClient.Tests.Conformance
{
    using OBSStudioClient.Enums;
    using OBSStudioClient.Messages;
    using System.Reflection;

    /// <summary>
    /// Checks the shape of what the client offers against the protocol: that every member of a request, a response and an event holds the
    /// kind of value that the protocol documents (a string, a number, a boolean, an object or an array), and that a field that a request
    /// can leave out is a parameter that can be left out (and the other way around). <see cref="ProtocolCoverageTests"/> checks that
    /// the names are there; this checks what they are.
    /// </summary>
    /// <remarks>
    /// The members are generated from the same protocol definition that the snapshot is written from, so this is a check of the generator and
    /// of the decisions of the overlay (which give a field a C# type by its name, and widen what can be null) against the protocol itself, not
    /// of the protocol. The tests that send and receive every request and event show that a value of the documented type can be written and
    /// read; they cannot show that a parameter is optional. The protocol marks no field of a response or of an event as optional (it says
    /// "null if" in the description), so that is not checked.
    /// </remarks>
    public class ProtocolShapeTests
    {
        // Parameters that the client adds to a request, and that the protocol has no field for.
        private static readonly HashSet<string> ClientParameters = new(StringComparer.Ordinal) { "cancellationToken" };

        // Where the client differs from the shape of the protocol on purpose: <Request>.<parameter>, and why. A new difference has to be a decision too.
        private static readonly Dictionary<string, string> Decisions = new(StringComparer.Ordinal)
        {
            ["SetProfileParameter.parameterValue"] = "the protocol says the field is required, but a null deletes the parameter, so it is sent as null (request_nulls in overlay.toml)",
            ["TriggerHotkeyByKeySequence.keyModifier"] = "the methods are written by hand, and take the flags of one enum (KeyModifier) for the object keyModifiers",
        };

        [Fact]
        public void TheDecisions_StillApply()
        {
            var protocol = ProtocolSnapshot.Current;
            var problems = new List<string>();

            foreach (var decision in Decisions.Keys.OrderBy(key => key, StringComparer.Ordinal))
            {
                var (request, parameter) = (decision[..decision.IndexOf('.')], decision[(decision.IndexOf('.') + 1)..]);
                var exists = protocol.Requests.ContainsKey(request)
                    && typeof(ObsClient).GetMethods().Any(method => method.Name == request && method.GetParameters().Any(candidate => candidate.Name == parameter));
                if (!exists)
                {
                    problems.Add($"{decision} is not a parameter of a request method any more, so the decision can go");
                }
            }

            ConformanceAssert.NoProblems(problems, "The list of Decisions of ProtocolShapeTests has entries that no longer apply:");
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
                problems.AddRange(CheckParameters(ArgumentFactory.Describe(method), method.Name, protocol.Requests[method.Name], method));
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
                    problems.AddRange(CheckParameters(ArgumentFactory.Describe(builder), builder.Name[3..^7], request, builder));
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
        public void KindMatches_SaysWhetherATypeCanHoldWhatTheProtocolDocuments(string protocolType, Type type, bool expected)
        {
            Assert.Equal(expected, KindMatches(protocolType, type));
        }

        [Fact]
        public void TheParameterCheck_ReportsWhatDiffersFromTheProtocol()
        {
            var request = new ProtocolRequest(
                [
                    new("fine", "String", false),
                    new("canBeLeftOut", "Number", true),
                    new("shouldBeLeftOut", "String", true),
                    new("shouldBeGiven", "Boolean", false),
                    new("wrongKind", "Number", false),
                    new("list", "Array<String>", true),
                ],
                []);

            var method = typeof(ProtocolShapeTests).GetMethod(nameof(SyntheticRequest), BindingFlags.NonPublic | BindingFlags.Static)!;
            var problems = CheckParameters("Synthetic", "Synthetic", request, method).ToList();

            Assert.Contains(problems, problem => problem.Contains("'shouldBeLeftOut' is optional in the protocol, but the parameter cannot be left out", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'shouldBeGiven' is required in the protocol, but the parameter can be left out", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'wrongKind' is Number in the protocol, but the parameter is a String", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("the parameter 'notInProtocol' has no field in the protocol", StringComparison.Ordinal));
            Assert.Equal(4, problems.Count);
        }

        [Fact]
        public void TheMemberCheck_ReportsWhatDiffersFromTheProtocol()
        {
            var fields = new List<ProtocolField> { new("name", "String", false), new("count", "Number", false), new("flag", "Boolean", false), new("missing", "String", false) };

            var problems = CheckMembers("Synthetic", typeof(SyntheticResponse), fields).ToList();

            // A member that is missing is the business of the coverage tests, not of this one.
            Assert.Contains(problems, problem => problem.Contains("'count' is Number in the protocol, but SyntheticResponse.Count is a String", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'flag' is Boolean in the protocol, but SyntheticResponse.Flag is a Int32", StringComparison.Ordinal));
            Assert.Equal(2, problems.Count);
        }

        private static void SyntheticRequest(
            string fine,
            int? canBeLeftOut,
            string shouldBeLeftOut,
            bool? shouldBeGiven,
            string wrongKind,
            string[]? list,
            int notInProtocol,
            CancellationToken cancellationToken = default)
        {
        }

        private sealed class SyntheticResponse(string name, string count, int flag)
        {
            public string Name { get; } = name;

            public string Count { get; } = count;

            public int Flag { get; } = flag;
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

        private static IEnumerable<string> CheckParameters(string subject, string requestName, ProtocolRequest request, MethodInfo method)
        {
            var fields = request.RequestFields.ToDictionary(field => field.Name, StringComparer.Ordinal);
            var nullability = new NullabilityInfoContext();

            foreach (var parameter in method.GetParameters().Where(parameter => !ClientParameters.Contains(parameter.Name!) && !Decisions.ContainsKey($"{requestName}.{parameter.Name}")))
            {
                var underlying = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
                var name = parameter.Name!;

                if (ArgumentFactory.IsRef(underlying))
                {
                    // One parameter for the pair of fields that identify an object by its name or by its UUID.
                    foreach (var suffix in new[] { "Name", "Uuid" }.Where(suffix => !fields.ContainsKey(name + suffix)))
                    {
                        yield return $"{subject}: the parameter '{name}' identifies an object, but the protocol has no field '{name}{suffix}'";
                    }

                    continue;
                }

                if (!fields.TryGetValue(name, out var field))
                {
                    yield return $"{subject}: the parameter '{name}' has no field in the protocol";
                    continue;
                }

                if (!KindMatches(field.Type, underlying))
                {
                    yield return $"{subject}: '{name}' is {field.Type} in the protocol, but the parameter is a {FriendlyName(parameter.ParameterType)}";
                }

                var canBeLeftOut = parameter.ParameterType.IsValueType
                    ? Nullable.GetUnderlyingType(parameter.ParameterType) is not null
                    : nullability.Create(parameter).WriteState == NullabilityState.Nullable;
                if (field.Optional && !canBeLeftOut)
                {
                    yield return $"{subject}: '{name}' is optional in the protocol, but the parameter cannot be left out";
                }
                else if (!field.Optional && canBeLeftOut)
                {
                    yield return $"{subject}: '{name}' is required in the protocol, but the parameter can be left out";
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
                "Object" => !type.IsPrimitive && !type.IsEnum && type != typeof(string) && type != typeof(Guid) && ElementTypeOf(type) is null,
                _ => throw new NotSupportedException($"The protocol type '{protocolType}' is not known to {nameof(ProtocolShapeTests)}; add it."),
            };
        }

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
