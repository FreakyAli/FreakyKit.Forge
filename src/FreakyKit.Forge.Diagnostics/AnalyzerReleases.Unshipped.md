### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
FKF001 | FreakyKit.Forge.Mode | Info | Explicit mode activated
FKF002 | FreakyKit.Forge.Mode | Warning | Method ignored in explicit mode
FKF003 | FreakyKit.Forge.Mode | Error | Forge class not static
FKF004 | FreakyKit.Forge.Mode | Error | Forge class not partial
FKF005 | FreakyKit.Forge.Mode | Error | Forge attribute on non-class type
FKF010 | FreakyKit.Forge.Mode | Warning | Private forge method ignored
FKF011 | FreakyKit.Forge.Mode | Info | Private visibility enabled
FKF020 | FreakyKit.Forge.MethodShape | Error | Forge method declares a body
FKF021 | FreakyKit.Forge.MethodShape | Warning | ForgeMethod has invalid shape
FKF022 | FreakyKit.Forge.MethodShape | Info | Forge-shaped method implemented by hand
FKF030 | FreakyKit.Forge.MethodShape | Error | Forge method name overloaded
FKF040 | FreakyKit.Forge.MethodShape | Info | Update mode activated
FKF041 | FreakyKit.Forge.MethodShape | Error | Update destination has no settable members
FKF042 | FreakyKit.Forge.MethodShape | Warning | Zero members mapped
FKF043 | FreakyKit.Forge.MethodShape | Warning | Flattening enabled but no members flattened
FKF050 | FreakyKit.Forge.MethodShape | Info | Before hook detected
FKF051 | FreakyKit.Forge.MethodShape | Info | After hook detected
FKF100 | FreakyKit.Forge.MemberMatching | Warning | Destination member missing source
FKF101 | FreakyKit.Forge.MemberMatching | Warning | Source member unused
FKF102 | FreakyKit.Forge.MemberMatching | Info | Member ignored via [ForgeIgnore]
FKF103 | FreakyKit.Forge.MemberMatching | Info | Custom member mapping
FKF104 | FreakyKit.Forge.MemberMatching | Error | ForgeMap target not found
FKF105 | FreakyKit.Forge.MemberMatching | Warning | Duplicate ForgeMap target
FKF106 | FreakyKit.Forge.MemberMatching | Info | Flattened mapping applied
FKF107 | FreakyKit.Forge.MemberMatching | Info | Read-only destination member skipped
FKF108 | FreakyKit.Forge.MemberMatching | Info | Write-only source member skipped
FKF109 | FreakyKit.Forge.MemberMatching | Warning | Member both ignored and explicitly mapped
FKF110 | FreakyKit.Forge.MemberMatching | Error | Strict: destination member missing source
FKF111 | FreakyKit.Forge.MemberMatching | Error | Strict: source member unused
FKF112 | FreakyKit.Forge.MemberMatching | Warning | ForgeMap target is the member's own name
FKF113 | FreakyKit.Forge.MemberMatching | Info | Member not accessible to generated code
FKF114 | FreakyKit.Forge.MemberMatching | Error | Strict: read-only destination member
FKF200 | FreakyKit.Forge.TypeSafety | Error | Incompatible member types
FKF201 | FreakyKit.Forge.TypeSafety | Warning | Nullable value type to non-nullable mapping
FKF202 | FreakyKit.Forge.TypeSafety | Info | Nullable mapping applied
FKF203 | FreakyKit.Forge.TypeSafety | Warning | Lossy implicit conversion
FKF204 | FreakyKit.Forge.TypeSafety | Error | Unsupported forge method type
FKF210 | FreakyKit.Forge.TypeSafety | Info | Enum cast mapping
FKF211 | FreakyKit.Forge.TypeSafety | Info | Enum name-based mapping
FKF212 | FreakyKit.Forge.TypeSafety | Warning | Enum member missing in destination
FKF220 | FreakyKit.Forge.TypeSafety | Info | Type converter used
FKF221 | FreakyKit.Forge.TypeSafety | Warning | Invalid converter signature
FKF222 | FreakyKit.Forge.TypeSafety | Warning | Duplicate converter for type pair
FKF230 | FreakyKit.Forge.TypeSafety | Info | Enum ↔ string mapping applied
FKF300 | FreakyKit.Forge.Nested | Warning | Nested forging disabled
FKF301 | FreakyKit.Forge.Nested | Error | Circular nested forge detected
FKF310 | FreakyKit.Forge.Nested | Info | Collection mapping applied
FKF311 | FreakyKit.Forge.Nested | Info | Same-type collection reference-shared
FKF312 | FreakyKit.Forge.Nested | Info | Same-type reference member shared
FKF313 | FreakyKit.Forge.Nested | Warning | Conflicting ShareReference between source and destination
FKF314 | FreakyKit.Forge.Nested | Warning | NullFallback has no effect on value type
FKF315 | FreakyKit.Forge.Nested | Error | IgnoreIfNull and NullFallback cannot both be set
FKF316 | FreakyKit.Forge.MemberMatching | Error | Conditional guard has no effect on init-only member
FKF400 | FreakyKit.Forge.MemberDiscovery | Warning | Field ignored
FKF401 | FreakyKit.Forge.MemberDiscovery | Info | Fields enabled
FKF500 | FreakyKit.Forge.Construction | Error | Constructor ambiguity
FKF501 | FreakyKit.Forge.Construction | Error | Missing constructor parameter
FKF502 | FreakyKit.Forge.Construction | Error | No viable constructor
FKF503 | FreakyKit.Forge.Construction | Error | Destination type not instantiable
FKF504 | FreakyKit.Forge.MethodShape | Error | Expression generation incompatible with update method
FKF505 | FreakyKit.Forge.MethodShape | Warning | Hooks ignored in generated expression
FKF506 | FreakyKit.Forge.TypeSafety | Info | Member excluded from generated expression
FKF507 | FreakyKit.Forge.Nested | Error | Circular nested forge in expression property
FKF508 | FreakyKit.Forge.Nested | Warning | Deep nested-forge inlining in expression property
FKF509 | FreakyKit.Forge.Nested | Error | Expression nesting depth limit exceeded
FKF510 | FreakyKit.Forge.MemberMatching | Error | Condition method not found
FKF511 | FreakyKit.Forge.MemberMatching | Error | Condition method has invalid signature
FKF512 | FreakyKit.Forge.MemberMatching | Error | Condition method not accessible
FKF513 | FreakyKit.Forge.MemberMatching | Warning | Condition method shadowed by included class
FKF514 | FreakyKit.Forge.TypeSafety | Warning | Expression property not generated
FKF520 | FreakyKit.Forge.Nested | Error | Included forge class not found
FKF521 | FreakyKit.Forge.Nested | Error | Included class is not a forge class
FKF522 | FreakyKit.Forge.Nested | Error | Circular forge class includes detected
FKF523 | FreakyKit.Forge.Nested | Warning | Nested forge method shadowed by included class
FKF524 | FreakyKit.Forge.Nested | Error | ForgeUses requires Forge attribute
FKF525 | FreakyKit.Forge.Nested | Error | ForgeMethod without Forge class
FKF526 | FreakyKit.Forge.Nested | Error | ForgeConverter without Forge class
FKF527 | FreakyKit.Forge.MemberMatching | Warning | ForgeMap has no effect
FKF528 | FreakyKit.Forge.MemberMatching | Warning | ForgeIgnore has no effect
FKF530 | FreakyKit.Forge.MemberMatching | Error | Ambiguous flattening
FKF531 | FreakyKit.Forge.MemberMatching | Info | Deep flattening detected
FKF532 | FreakyKit.Forge.MemberMatching | Error | Flattening nesting depth limit exceeded
FKF533 | FreakyKit.Forge.Includes | Error | Included profile forge class not found
FKF534 | FreakyKit.Forge.Includes | Error | Included profile class is not a forge class
FKF535 | FreakyKit.Forge.Includes | Error | Circular forge profile includes detected
FKF536 | FreakyKit.Forge.Includes | Warning | No compatible method in included profile class
FKF537 | FreakyKit.Forge.Includes | Info | Included assignment shadowed by local assignment
FKF538 | FreakyKit.Forge.Includes | Error | ForgeIncludes requires Forge attribute
FKF539 | FreakyKit.Forge.Includes | Info | Included assignment skipped — destination member not found
FKF540 | FreakyKit.Forge.Includes | Info | Included assignment skipped — constructor provides member
FKF541 | FreakyKit.Forge.Includes | Info | Included init-only assignment skipped in update method
FKF542 | FreakyKit.Forge.Includes | Info | Included assignment deduplicated (diamond include)
FKF543 | FreakyKit.Forge.Includes | Warning | Included profile method could not be extracted
FKF544 | FreakyKit.Forge.MemberMatching | Warning | Flattening path type mismatch
FKF545 | FreakyKit.Forge.MethodShape | Error | Unsupported generic forge method
FKF546 | FreakyKit.Forge.MethodShape | Warning | Mapper parameter is not used
FKF547 | FreakyKit.Forge.Includes | Warning | Included profile assignment needs a mapper
FKF700 | FreakyKit.Forge.TypeSafety | Error | Dictionary key type is not string
FKF701 | FreakyKit.Forge.TypeSafety | Error | Unsupported dictionary value type
FKF702 | FreakyKit.Forge.TypeSafety | Error | MissingKeyPolicy.ReturnNull on non-nullable type
FKF703 | FreakyKit.Forge.TypeSafety | Warning | Dictionary destination member can't be set
FKF800 | FreakyKit.Forge.Polymorphic | Error | Polymorphic mapping method not found
FKF801 | FreakyKit.Forge.Polymorphic | Error | Polymorphic mapping return type mismatch
FKF802 | FreakyKit.Forge.Polymorphic | Error | Polymorphic mapping source type mismatch
FKF803 | FreakyKit.Forge.Polymorphic | Error | Unreachable polymorphic pattern
FKF804 | FreakyKit.Forge.Polymorphic | Error | Incompatible options on polymorphic dispatch method
FKF805 | FreakyKit.Forge.Polymorphic | Error | Expression generation not supported for polymorphic dispatch
FKF806 | FreakyKit.Forge.Polymorphic | Error | Duplicate polymorphic source type
FKF807 | FreakyKit.Forge.Polymorphic | Error | ForgePolymorphic without Forge class
FKF808 | FreakyKit.Forge.Polymorphic | Error | Invalid ForgePolymorphic arguments
