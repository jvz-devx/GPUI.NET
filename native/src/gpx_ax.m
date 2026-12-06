// NSAccessibility export of the core accessibility tree (PARITY 3.4, agent A). Behaviour follows upstream GPUI's role:
// gpui_macos exposes the window's accessibility tree to VoiceOver (upstream does it through AccessKit, crates/gpui/src/platform/mac).
// Here the C# side sends the core's AccessibilityTree as flat GpxAxNode records; each node becomes an NSAccessibilityElement
// whose identity is kept across updates by the stable node id. Implementation is original.
#import "gpx_ax.h"

// M3: the AXValue of a secure field: one U+2022 per hidden character, as NSSecureTextField reports it. The text never reaches this file.
static NSString* ax_bullets(NSInteger n) {
    return n <= 0 ? @"" : [@"" stringByPaddingToLength:(NSUInteger)n withString:@"\u2022" startingAtIndex:0];
}

@implementation GpxAxElement
- (BOOL)isAccessibilityElement { return YES; }
- (id)accessibilityParent { return self.axParent; }
- (NSRect)accessibilityFrame {
    NSView* v = self.hostView; NSWindow* win = v.window;
    if (!v || !win) return NSZeroRect;
    return [win convertRectToScreen:[v convertRect:self.local toView:nil]];
}
- (id)accessibilityWindow { return self.hostView.window; }
- (id)accessibilityTopLevelUIElement { return self.hostView.window; }
- (BOOL)isAccessibilitySelectorAllowed:(SEL)s {
    if (s == @selector(accessibilityPerformPress)) return (self.actions & GPX_AX_ACT_PRESS) != 0;
    if (s == @selector(accessibilityPerformShowMenu)) return (self.actions & GPX_AX_ACT_SHOWMENU) != 0;
    if (s == @selector(setAccessibilityDisclosed:) || s == @selector(setAccessibilityExpanded:))
        return (self.actions & (GPX_AX_ACT_EXPAND | GPX_AX_ACT_COLLAPSE)) != 0;
    if (s == @selector(accessibilityPerformIncrement)) return (self.actions & GPX_AX_ACT_INCREMENT) != 0;
    if (s == @selector(accessibilityPerformDecrement)) return (self.actions & GPX_AX_ACT_DECREMENT) != 0;
    if (s == @selector(setAccessibilityFocused:)) return (self.actions & GPX_AX_ACT_FOCUS) != 0;
    if (self.secure && (s == @selector(setAccessibilityValue:) || s == @selector(setAccessibilitySelectedText:))) return NO;   // M3
    return [super isAccessibilitySelectorAllowed:s];
}
- (BOOL)run:(int32_t)action { return gpx_view_ax_action(self.hostView, self.nodeId, action) != 0; }
- (BOOL)accessibilityPerformPress { return (self.actions & GPX_AX_ACT_PRESS) && [self run:GPX_AX_PRESS]; }
- (BOOL)accessibilityPerformIncrement { return (self.actions & GPX_AX_ACT_INCREMENT) && [self run:GPX_AX_INCREMENT]; }
- (BOOL)accessibilityPerformDecrement { return (self.actions & GPX_AX_ACT_DECREMENT) && [self run:GPX_AX_DECREMENT]; }
// An assistive client setting AXFocused asks the app to move focus; the new focus comes back with the next tree.
- (void)setAccessibilityFocused:(BOOL)f { if (f && (self.actions & GPX_AX_ACT_FOCUS)) [self run:GPX_AX_FOCUS]; }
- (void)gpxSetFocused:(BOOL)f { [super setAccessibilityFocused:f]; }
- (BOOL)accessibilityPerformShowMenu { return (self.actions & GPX_AX_ACT_SHOWMENU) && [self run:GPX_AX_SHOWMENU]; }
// AXDisclosing (outline rows) and AXExpanded (disclosures, combo boxes) are settable: an assistive client setting them asks the app to
// expand or collapse; the new state comes back with the next tree (gpxSetDisclosed / gpxSetExpanded), as for focus.
- (BOOL)gpxDisclose:(BOOL)open {
    int32_t need = open ? GPX_AX_ACT_EXPAND : GPX_AX_ACT_COLLAPSE;
    return (self.actions & need) && [self run:open ? GPX_AX_EXPAND : GPX_AX_COLLAPSE];
}
// Mirroring the tree sets the stored state through super; AppKit's setters may call back into accessibilitySetValue:forAttribute:,
// so 'mirroring' marks those calls as ours (not a client request) to avoid routing them to the app.
- (void)setAccessibilityDisclosed:(BOOL)d { if (self.mirroring) [super setAccessibilityDisclosed:d]; else [self gpxDisclose:d]; }
- (void)setAccessibilityExpanded:(BOOL)e { if (self.mirroring) [super setAccessibilityExpanded:e]; else [self gpxDisclose:e]; }
- (void)gpxSetDisclosed:(BOOL)d { self.mirroring = YES; [super setAccessibilityDisclosed:d]; self.mirroring = NO; }
- (void)gpxSetExpanded:(BOOL)e { self.mirroring = YES; [super setAccessibilityExpanded:e]; self.mirroring = NO; }
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
// NSAccessibilityElement implements only part of the attribute-based API (accessibilityActionNames is missing): call super only
// where it exists.
static BOOL super_has(SEL s) { return [NSAccessibilityElement instancesRespondToSelector:s]; }
// Extra attributes go through the attribute-based NSAccessibility entry points (what the accessibility server calls for a named
// attribute); everything else falls through to the property-based implementation.
- (NSArray<NSAccessibilityAttributeName>*)accessibilityAttributeNames {
    NSArray* base = super_has(_cmd) ? ([super accessibilityAttributeNames] ?: @[]) : @[];
    if (self.extraAttributes.count == 0 && !self.secure) return base;
    NSMutableArray* all = [base mutableCopy];
    for (NSString* k in self.extraAttributes) if (![all containsObject:k]) [all addObject:k];
    if (self.secure)
        for (NSString* k in @[NSAccessibilityValueAttribute, NSAccessibilityNumberOfCharactersAttribute, NSAccessibilitySelectedTextAttribute])
            if (![all containsObject:k]) [all addObject:k];
    return all;
}
- (id)accessibilityAttributeValue:(NSAccessibilityAttributeName)attribute {
    if (self.secure) {   // M3: by-name reads of a secure field answer the masked forms too
        if ([attribute isEqualToString:NSAccessibilityValueAttribute]) return ax_bullets(self.secureLength);
        if ([attribute isEqualToString:NSAccessibilityNumberOfCharactersAttribute]) return @(self.secureLength);
        if ([attribute isEqualToString:NSAccessibilitySelectedTextAttribute]) return @"";
    }
    id v = self.extraAttributes[attribute];
    return v ?: (super_has(_cmd) ? [super accessibilityAttributeValue:attribute] : nil);
}
// Setting AXDisclosing / AXExpanded by name (attribute-based clients) routes like the property setters.
- (BOOL)accessibilityIsAttributeSettable:(NSAccessibilityAttributeName)attribute {
    if (self.secure && ([attribute isEqualToString:NSAccessibilityValueAttribute] || [attribute isEqualToString:NSAccessibilitySelectedTextAttribute]))
        return NO;   // M3: a client cannot write (or probe by writing) a secure field's value
    if ([attribute isEqualToString:NSAccessibilityDisclosingAttribute] || [attribute isEqualToString:NSAccessibilityExpandedAttribute])
        return (self.actions & (GPX_AX_ACT_EXPAND | GPX_AX_ACT_COLLAPSE)) != 0;
    return super_has(_cmd) ? [super accessibilityIsAttributeSettable:attribute] : NO;
}
- (void)accessibilitySetValue:(id)value forAttribute:(NSAccessibilityAttributeName)attribute {
    if (!self.mirroring && self.secure && ([attribute isEqualToString:NSAccessibilityValueAttribute] || [attribute isEqualToString:NSAccessibilitySelectedTextAttribute]))
        return;
    if (!self.mirroring && ([attribute isEqualToString:NSAccessibilityDisclosingAttribute] || [attribute isEqualToString:NSAccessibilityExpandedAttribute])) {
        if ([value respondsToSelector:@selector(boolValue)]) [self gpxDisclose:[value boolValue]];
        return;
    }
    if (super_has(_cmd)) [super accessibilitySetValue:value forAttribute:attribute];
}
// AXShowMenu by name (attribute-based clients).
- (NSArray<NSAccessibilityActionName>*)accessibilityActionNames {
    NSArray* base = super_has(_cmd) ? ([super accessibilityActionNames] ?: @[]) : @[];
    if (!(self.actions & GPX_AX_ACT_SHOWMENU) || [base containsObject:NSAccessibilityShowMenuAction]) return base;
    return [base arrayByAddingObject:NSAccessibilityShowMenuAction];
}
- (void)accessibilityPerformAction:(NSAccessibilityActionName)action {
    if ([action isEqualToString:NSAccessibilityShowMenuAction] && (self.actions & GPX_AX_ACT_SHOWMENU)) { [self run:GPX_AX_SHOWMENU]; return; }
    if (super_has(_cmd)) [super accessibilityPerformAction:action];
}
// M3: text attributes of a secure field. Parameterized reads by name (AXStringForRange, AXAttributedStringForRange) and the
// property-based ones answer bullets for the part of the range inside the hidden text; other elements keep AppKit's defaults.
- (NSArray<NSAccessibilityParameterizedAttributeName>*)accessibilityParameterizedAttributeNames {
    NSArray* base = super_has(_cmd) ? ([super accessibilityParameterizedAttributeNames] ?: @[]) : @[];
    if (!self.secure) return base;
    NSMutableArray* all = [base mutableCopy];
    for (NSString* k in @[NSAccessibilityStringForRangeParameterizedAttribute, NSAccessibilityAttributedStringForRangeParameterizedAttribute])
        if (![all containsObject:k]) [all addObject:k];
    return all;
}
- (id)accessibilityAttributeValue:(NSAccessibilityParameterizedAttributeName)attribute forParameter:(id)parameter {
    if (self.secure && [parameter isKindOfClass:[NSValue class]]) {
        if ([attribute isEqualToString:NSAccessibilityStringForRangeParameterizedAttribute]) return [self accessibilityStringForRange:[parameter rangeValue]];
        if ([attribute isEqualToString:NSAccessibilityAttributedStringForRangeParameterizedAttribute])
            return [self accessibilityAttributedStringForRange:[parameter rangeValue]];
    }
    return super_has(_cmd) ? [super accessibilityAttributeValue:attribute forParameter:parameter] : nil;
}
#pragma clang diagnostic pop
- (NSInteger)accessibilityNumberOfCharacters {
    if (self.secure) return self.secureLength;
    return super_has(_cmd) ? [super accessibilityNumberOfCharacters] : 0;
}
- (NSString*)accessibilitySelectedText {
    if (self.secure) return @"";
    return super_has(_cmd) ? [super accessibilitySelectedText] : nil;
}
- (NSString*)accessibilityStringForRange:(NSRange)range {
    if (self.secure) {
        NSUInteger len = (NSUInteger)self.secureLength;
        if (range.location >= len) return @"";
        return ax_bullets((NSInteger)MIN(range.length, len - range.location));
    }
    return super_has(_cmd) ? [super accessibilityStringForRange:range] : nil;
}
- (NSAttributedString*)accessibilityAttributedStringForRange:(NSRange)range {
    if (self.secure) return [[NSAttributedString alloc] initWithString:[self accessibilityStringForRange:range]];
    return super_has(_cmd) ? [super accessibilityAttributedStringForRange:range] : nil;
}
@end

@implementation GpxAxTree
@end

static NSString* ax_str(const GpxAxNode* n, const uint16_t* s, int k) {
    if (n->str_len[k] < 0 || !s) return nil;
    return [[NSString alloc] initWithCharacters:(const unichar*)(s + n->str_off[k]) length:(NSUInteger)n->str_len[k]];
}
static BOOL same(id a, id b) { return a == b || [a isEqual:b]; }

void gpx_ax_apply(GpxAxTree* t, NSView* view, const GpxAxNode* nodes, int32_t count, const uint16_t* s, int32_t focused) {
    NSDictionary<NSString*, GpxAxElement*>* prev = t.byId ?: @{};
    NSMutableDictionary<NSString*, GpxAxElement*>* next = [NSMutableDictionary dictionaryWithCapacity:(NSUInteger)count];
    NSMutableArray<GpxAxElement*>* ordered = [NSMutableArray arrayWithCapacity:(NSUInteger)count];
    NSMutableArray<GpxAxElement*>* valueChanged = [NSMutableArray array];
    BOOL layout = (NSUInteger)count != t.ordered.count;
    for (int32_t i = 0; i < count; i++) {
        const GpxAxNode* n = &nodes[i];
        NSString* nid = ax_str(n, s, 0) ?: [NSString stringWithFormat:@"#%d", i];
        GpxAxElement* e = prev[nid];
        BOOL fresh = !e || next[nid] != nil;   // a duplicate id in one tree gets its own element
        if (fresh) { e = [GpxAxElement new]; e.nodeId = nid; layout = YES; }
        else if ((NSUInteger)i >= t.ordered.count || t.ordered[(NSUInteger)i] != e || e.parentIndex != n->parent) layout = YES;
        e.hostView = view;
        e.parentIndex = n->parent;
        e.accessibilityRole = ax_str(n, s, 1) ?: NSAccessibilityGroupRole;
        e.accessibilitySubrole = ax_str(n, s, 2);
        e.accessibilityLabel = ax_str(n, s, 3);
        e.accessibilityHelp = ax_str(n, s, 4);
        e.accessibilityIdentifier = ax_str(n, s, 6);
        e.accessibilityPlaceholderValue = ax_str(n, s, 7);
        e.accessibilityEnabled = (n->flags & GPX_AX_DISABLED) == 0;
        if (n->flags & GPX_AX_HAS_SELECTED) e.accessibilitySelected = (n->flags & GPX_AX_SELECTED) != 0;
        BOOL disclosable = (n->flags & GPX_AX_HAS_EXPANDED) && n->level > 0;   // tree row with children: AXDisclosing
        e.hasDisclosing = disclosable;
        if (n->flags & GPX_AX_HAS_EXPANDED) {
            BOOL open = (n->flags & GPX_AX_EXPANDED) != 0;
            [e gpxSetExpanded:open];
            if (disclosable) [e gpxSetDisclosed:open];
        }
        e.hasLevel = n->level > 0;
        e.accessibilityDisclosureLevel = n->level > 0 ? n->level - 1 : 0;
        int32_t index = n->row_index >= 0 && n->col_index < 0 ? n->row_index : n->pos_in_set > 0 ? n->pos_in_set - 1 : -1;
        e.hasIndex = index >= 0;
        e.accessibilityIndex = index >= 0 ? index : 0;
        e.hasGridSize = n->row_count >= 0 || n->col_count >= 0;
        e.accessibilityRowCount = n->row_count >= 0 ? n->row_count : 0;
        e.accessibilityColumnCount = n->col_count >= 0 ? n->col_count : 0;
        e.hasCellRange = n->row_index >= 0 && n->col_index >= 0;
        e.accessibilityRowIndexRange = e.hasCellRange ? NSMakeRange((NSUInteger)n->row_index, 1) : NSMakeRange(0, 0);
        e.accessibilityColumnIndexRange = e.hasCellRange ? NSMakeRange((NSUInteger)n->col_index, 1) : NSMakeRange(0, 0);
        NSMutableDictionary* extra = [NSMutableDictionary dictionary];
        if (n->pos_in_set > 0) extra[@"AXARIAPosInSet"] = @(n->pos_in_set);
        if (n->set_size >= 0) extra[@"AXARIASetSize"] = @(n->set_size);
        if (n->row_count >= 0) extra[@"AXARIARowCount"] = @(n->row_count);
        if (n->col_count >= 0) extra[@"AXARIAColumnCount"] = @(n->col_count);
        if (n->row_index >= 0) extra[@"AXARIARowIndex"] = @(n->row_index + 1);      // ARIA indices are 1-based
        if (n->col_index >= 0) extra[@"AXARIAColumnIndex"] = @(n->col_index + 1);
        NSString* keys = ax_str(n, s, 8);
        if (keys) extra[@"AXKeyShortcutsValue"] = keys;
        NSString* cmdChar = ax_str(n, s, 9);
        if (cmdChar) { extra[@"AXMenuItemCmdChar"] = cmdChar; extra[@"AXMenuItemCmdModifiers"] = @(n->cmd_mods >= 0 ? n->cmd_mods : 0); }
        // AppKit does not answer these by attribute name for every role (AXGroup rows, AXTable here returned nil), so they are
        // served explicitly as well as set as properties.
        if (n->level > 0) extra[NSAccessibilityDisclosureLevelAttribute] = @(n->level - 1);
        if (disclosable) extra[NSAccessibilityDisclosingAttribute] = @((n->flags & GPX_AX_EXPANDED) != 0);
        if (index >= 0) extra[NSAccessibilityIndexAttribute] = @(index);
        if (n->row_count >= 0) extra[NSAccessibilityRowCountAttribute] = @(n->row_count);
        if (n->col_count >= 0) extra[NSAccessibilityColumnCountAttribute] = @(n->col_count);
        if (e.hasCellRange) {
            extra[NSAccessibilityRowIndexRangeAttribute] = [NSValue valueWithRange:NSMakeRange((NSUInteger)n->row_index, 1)];
            extra[NSAccessibilityColumnIndexRangeAttribute] = [NSValue valueWithRange:NSMakeRange((NSUInteger)n->col_index, 1)];
        }
        e.extraAttributes = extra;
        // M3: a secure node carries only its length; whatever string the record holds is ignored.
        // The comparison reads the old value: AppKit may answer accessibilityValue through accessibilityAttributeValue:, which masks by
        // the element's current secure state, so that state changes only after it.
        BOOL secure = (n->flags & GPX_AX_SECURE) != 0;
        NSInteger secureLength = secure ? MAX(0, n->secure_len) : 0;
        id value = secure ? ax_bullets(secureLength) : (n->flags & GPX_AX_NUMERIC) ? @(n->value) : ax_str(n, s, 5);
        BOOL valueChange = !same(e.accessibilityValue, value);
        e.mirroring = YES;
        if (valueChange) e.accessibilityValue = value;
        e.secure = secure; e.secureLength = secureLength;
        e.mirroring = NO;
        if (valueChange && !fresh) [valueChanged addObject:e];
        e.accessibilityMinValue = (n->flags & GPX_AX_HAS_MIN) ? @(n->min) : nil;
        e.accessibilityMaxValue = (n->flags & GPX_AX_HAS_MAX) ? @(n->max) : nil;
        NSRect r = NSMakeRect(n->x, n->y, n->w, n->h);
        if (!NSEqualRects(r, e.local)) { e.local = r; if (!fresh) layout = YES; }
        e.actions = n->flags & (int32_t)0xFFFF0000;
        next[nid] = e;
        [ordered addObject:e];
    }
    for (NSString* k in prev) if (!next[k]) {
        layout = YES;
        NSAccessibilityPostNotification(prev[k], NSAccessibilityUIElementDestroyedNotification);
        t.destroyedNotes++;
    }
    NSMutableArray<GpxAxElement*>* roots = [NSMutableArray array];
    NSMutableArray<NSMutableArray*>* kids = [NSMutableArray arrayWithCapacity:(NSUInteger)count];
    for (int32_t i = 0; i < count; i++) [kids addObject:[NSMutableArray array]];
    for (int32_t i = 0; i < count; i++) {
        GpxAxElement* e = ordered[(NSUInteger)i];
        int32_t p = nodes[i].parent;
        if (p < 0 || p >= i) { [roots addObject:e]; e.axParent = view; }
        else { [kids[(NSUInteger)p] addObject:e]; e.axParent = ordered[(NSUInteger)p]; }
    }
    for (int32_t i = 0; i < count; i++) ordered[(NSUInteger)i].accessibilityChildren = kids[(NSUInteger)i];
    t.byId = next; t.ordered = ordered; t.roots = roots; t.updates++;

    GpxAxElement* f = focused >= 0 && focused < count ? ordered[(NSUInteger)focused] : nil;
    for (GpxAxElement* e in ordered) if (e.isAccessibilityFocused != (e == f)) [e gpxSetFocused:e == f];
    BOOL focusChanged = f != t.focused;
    t.focused = f;
    if (layout) { NSAccessibilityPostNotification(view, NSAccessibilityLayoutChangedNotification); t.layoutNotes++; }
    for (GpxAxElement* e in valueChanged) { NSAccessibilityPostNotification(e, NSAccessibilityValueChangedNotification); t.valueNotes++; }
    if (focusChanged) { NSAccessibilityPostNotification(f ?: (id)view, NSAccessibilityFocusedUIElementChangedNotification); t.focusNotes++; }
}

id gpx_ax_hit_test(GpxAxTree* t, NSPoint p) {
    // Last painted wins: children come after their parents, so the deepest element under the point is found first.
    for (GpxAxElement* e in t.ordered.reverseObjectEnumerator) if (NSPointInRect(p, e.accessibilityFrame)) return e;
    return nil;
}

static NSString* actions_of(id e) {
    NSMutableArray* a = [NSMutableArray array];
    if ([e respondsToSelector:@selector(accessibilityPerformPress)] && [e isAccessibilitySelectorAllowed:@selector(accessibilityPerformPress)]) [a addObject:@"press"];
    if ([e respondsToSelector:@selector(setAccessibilityFocused:)] && [e isAccessibilitySelectorAllowed:@selector(setAccessibilityFocused:)]) [a addObject:@"focus"];
    if ([e respondsToSelector:@selector(accessibilityPerformIncrement)] && [e isAccessibilitySelectorAllowed:@selector(accessibilityPerformIncrement)]) [a addObject:@"increment"];
    if ([e respondsToSelector:@selector(accessibilityPerformDecrement)] && [e isAccessibilitySelectorAllowed:@selector(accessibilityPerformDecrement)]) [a addObject:@"decrement"];
    if ([e isKindOfClass:[GpxAxElement class]] && [e isAccessibilitySelectorAllowed:@selector(setAccessibilityDisclosed:)]) {
        int32_t acts = ((GpxAxElement*)e).actions;
        if (acts & GPX_AX_ACT_EXPAND) [a addObject:@"expand"];
        if (acts & GPX_AX_ACT_COLLAPSE) [a addObject:@"collapse"];
    }
    if ([e respondsToSelector:@selector(accessibilityPerformShowMenu)] && [e isAccessibilitySelectorAllowed:@selector(accessibilityPerformShowMenu)]) [a addObject:@"showmenu"];
    return [a componentsJoinedByString:@","];
}

#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
// Reads the K2 properties back by attribute name, the way the accessibility server asks for them (accessibilityAttributeValue:).
static void append_extras(GpxAxElement* c, NSMutableString* out) {
    id (^v)(NSString*) = ^id(NSString* name) { return [c accessibilityAttributeValue:name]; };
    if (c.hasLevel) [out appendFormat:@" level=%@", v(NSAccessibilityDisclosureLevelAttribute)];
    if (c.hasDisclosing) [out appendFormat:@" disclosing=%@", v(NSAccessibilityDisclosingAttribute)];
    if (v(@"AXARIAPosInSet") || v(@"AXARIASetSize")) [out appendFormat:@" pos=%@/%@", v(@"AXARIAPosInSet") ?: @"?", v(@"AXARIASetSize") ?: @"?"];
    if (c.hasIndex) [out appendFormat:@" index=%@", v(NSAccessibilityIndexAttribute)];
    if (c.hasGridSize) [out appendFormat:@" rows=%@ cols=%@ aria-rows=%@ aria-cols=%@", v(NSAccessibilityRowCountAttribute),
        v(NSAccessibilityColumnCountAttribute), v(@"AXARIARowCount") ?: @"-", v(@"AXARIAColumnCount") ?: @"-"];
    if (c.hasCellRange) {
        NSRange r = [v(NSAccessibilityRowIndexRangeAttribute) rangeValue], k = [v(NSAccessibilityColumnIndexRangeAttribute) rangeValue];
        [out appendFormat:@" cell=%lu,%lu", (unsigned long)r.location, (unsigned long)k.location];
    }
    if (v(@"AXARIARowIndex") || v(@"AXARIAColumnIndex")) [out appendFormat:@" aria-row=%@ aria-col=%@", v(@"AXARIARowIndex") ?: @"-", v(@"AXARIAColumnIndex") ?: @"-"];
    if (v(@"AXKeyShortcutsValue")) [out appendFormat:@" keys=%@", v(@"AXKeyShortcutsValue")];
    if ([c accessibilityIsAttributeSettable:NSAccessibilityDisclosingAttribute]) [out appendString:@" disclosing-settable"];
    if ([[c accessibilityActionNames] containsObject:NSAccessibilityShowMenuAction]) [out appendString:@" AXShowMenu"];
    if (v(@"AXMenuItemCmdChar")) [out appendFormat:@" cmdchar=%@ cmdmods=%@", v(@"AXMenuItemCmdChar"), v(@"AXMenuItemCmdModifiers")];
    if (c.secure) {
        // M3: every way a client reads a secure field's text: by name, parameterized by name, and through the properties.
        NSRange all = NSMakeRange(0, (NSUInteger)c.secureLength + 2);
        [out appendFormat:@" secure ax-value=%@ chars=%@/%ld seltext=[%@]/[%@] range=[%@]/[%@] attributed=[%@] value-settable=%d value-selector-allowed=%d",
            v(NSAccessibilityValueAttribute), v(NSAccessibilityNumberOfCharactersAttribute), (long)[c accessibilityNumberOfCharacters],
            v(NSAccessibilitySelectedTextAttribute), [c accessibilitySelectedText],
            [c accessibilityAttributeValue:NSAccessibilityStringForRangeParameterizedAttribute forParameter:[NSValue valueWithRange:all]],
            [c accessibilityStringForRange:all],
            [[c accessibilityAttributeValue:NSAccessibilityAttributedStringForRangeParameterizedAttribute forParameter:[NSValue valueWithRange:all]] string],
            [c accessibilityIsAttributeSettable:NSAccessibilityValueAttribute], [c isAccessibilitySelectorAllowed:@selector(setAccessibilityValue:)]];
    }
}
#pragma clang diagnostic pop

static void dump_children(id el, NSView* view, int depth, NSMutableString* out) {
    for (id c in [el accessibilityChildren]) {
        NSRect scr = [c accessibilityFrame];
        NSRect vr = [view convertRect:[view.window convertRectFromScreen:scr] fromView:nil];   // back to view coords: checks the screen mapping
        NSString* sub = [c accessibilitySubrole];
        [out appendFormat:@"%*s%@%@ label=%@ value=%@ id=%@ enabled=%d focused=%d frame=%.0f,%.0f,%.0f,%.0f actions=%@",
            depth * 2, "", [c accessibilityRole], sub ? [@"/" stringByAppendingString:sub] : @"", [c accessibilityLabel] ?: @"",
            [c accessibilityValue] ?: @"", [c accessibilityIdentifier] ?: @"", [c isAccessibilityEnabled], [c isAccessibilityFocused],
            vr.origin.x, vr.origin.y, vr.size.width, vr.size.height, actions_of(c)];
        if ([c accessibilityHelp]) [out appendFormat:@" help=%@", [c accessibilityHelp]];
        if ([c accessibilityPlaceholderValue]) [out appendFormat:@" placeholder=%@", [c accessibilityPlaceholderValue]];
        if ([c accessibilityMinValue]) [out appendFormat:@" min=%@", [c accessibilityMinValue]];
        if ([c accessibilityMaxValue]) [out appendFormat:@" max=%@", [c accessibilityMaxValue]];
        if ([c isKindOfClass:[GpxAxElement class]]) append_extras((GpxAxElement*)c, out);
        if ([c accessibilityParent] != el) [out appendString:@" PARENT-MISMATCH"];
        [out appendString:@"\n"];
        dump_children(c, view, depth + 1, out);
    }
}

NSString* gpx_ax_dump(NSView* view) {
    NSMutableString* s = [NSMutableString string];
    [s appendFormat:@"%@ focused-element=%@\n", [view accessibilityRole], [[view accessibilityFocusedUIElement] accessibilityLabel] ?: @"<view>"];
    dump_children(view, view, 1, s);
    return s;
}

id gpx_ax_find_label(id root, NSString* label) {
    for (id c in [root accessibilityChildren]) {
        if ([[c accessibilityLabel] isEqualToString:label]) return c;
        id d = gpx_ax_find_label(c, label);
        if (d) return d;
    }
    return nil;
}

int32_t gpx_ax_perform(id e, int32_t action) {
    SEL sel = action == GPX_AX_PRESS ? @selector(accessibilityPerformPress)
            : action == GPX_AX_FOCUS ? @selector(setAccessibilityFocused:)
            : action == GPX_AX_INCREMENT ? @selector(accessibilityPerformIncrement)
            : action == GPX_AX_DECREMENT ? @selector(accessibilityPerformDecrement)
            : action == GPX_AX_SHOWMENU ? @selector(accessibilityPerformShowMenu)
            : action == GPX_AX_EXPAND || action == GPX_AX_COLLAPSE ? @selector(setAccessibilityDisclosed:) : NULL;
    if (!sel || ![e respondsToSelector:sel] || ![e isAccessibilitySelectorAllowed:sel]) return -1;
    if (action == GPX_AX_EXPAND || action == GPX_AX_COLLAPSE) {
        // As an assistive client does: set AXDisclosing (outline rows) or AXExpanded. The element refuses a direction it does not offer.
        if (![e isKindOfClass:[GpxAxElement class]]) return -1;
        GpxAxElement* g = e;
        BOOL open = action == GPX_AX_EXPAND;
        if (!(g.actions & (open ? GPX_AX_ACT_EXPAND : GPX_AX_ACT_COLLAPSE))) return -1;
        return [g gpxDisclose:open] ? 1 : 0;
    }
    if (action == GPX_AX_SHOWMENU) return [e accessibilityPerformShowMenu] ? 1 : 0;
    if (action == GPX_AX_FOCUS) { [e setAccessibilityFocused:YES]; return 1; }
    if (action == GPX_AX_PRESS) return [e accessibilityPerformPress] ? 1 : 0;
    if (action == GPX_AX_INCREMENT) return [e accessibilityPerformIncrement] ? 1 : 0;
    return [e accessibilityPerformDecrement] ? 1 : 0;
}
