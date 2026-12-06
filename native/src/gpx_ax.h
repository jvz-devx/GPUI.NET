// Accessibility elements (agent A, PARITY 3.4); see gpx_ax.m.
#pragma once
#import <AppKit/AppKit.h>
#import "gpx_internal.h"

// ---------------------------------------------------------------- accessibility (gpx_ax.m)
@interface GpxAxElement : NSAccessibilityElement
@property(nonatomic, copy) NSString* nodeId;
@property(nonatomic, assign) NSRect local;          // view coordinates (flipped, logical px)
@property(nonatomic, assign) int32_t actions;       // GPX_AX_ACT_*
@property(nonatomic, weak) NSView* hostView;
@property(nonatomic, weak) id axParent;             // weak: parents hold children, not the other way round
@property(nonatomic, assign) int32_t parentIndex;
// A2 (K2-a11y-export-for-A): values with no NSAccessibility property, served through accessibilityAttributeValue: under the names
// WebKit uses for the same ARIA properties (AXARIAPosInSet, AXARIASetSize, AXARIARowCount, AXARIAColumnCount, AXARIARowIndex,
// AXARIAColumnIndex, AXKeyShortcutsValue) and AppKit's menu item attributes (AXMenuItemCmdChar, AXMenuItemCmdModifiers).
@property(nonatomic, copy) NSDictionary<NSString*, id>* extraAttributes;
@property(nonatomic, assign) BOOL hasLevel, hasIndex, hasDisclosing, hasGridSize, hasCellRange;
@property(nonatomic, assign) BOOL mirroring;   // inside gpx_ax_apply's own state sets (not a client request)
// M3: secure (password) field, as NSSecureTextField reports it: AXTextField/AXSecureTextField, AXValue = secureLength bullets
// (U+2022), AXNumberOfCharacters = secureLength, AXSelectedText empty, string-for-range answers bullets; AXValue is not settable.
@property(nonatomic, assign) BOOL secure;
@property(nonatomic, assign) NSInteger secureLength;
@end
@interface GpxAxTree : NSObject
@property(nonatomic, strong) NSDictionary<NSString*, GpxAxElement*>* byId;
@property(nonatomic, strong) NSArray<GpxAxElement*>* ordered;   // paint order, parents first
@property(nonatomic, strong) NSArray<GpxAxElement*>* roots;
@property(nonatomic, weak) GpxAxElement* focused;
@property(nonatomic, assign) BOOL active;
@property(nonatomic, assign) int32_t updates, layoutNotes, focusNotes, valueNotes, destroyedNotes;
@end
void gpx_ax_apply(GpxAxTree* t, NSView* view, const GpxAxNode* nodes, int32_t count, const uint16_t* strings, int32_t focused);
id gpx_ax_hit_test(GpxAxTree* t, NSPoint screen);
NSString* gpx_ax_dump(NSView* view);
id gpx_ax_find_label(id root, NSString* label);
int32_t gpx_ax_perform(id element, int32_t action);
int32_t gpx_view_ax_action(NSView* view, NSString* nodeId, int32_t action);   // gpx_window.m: routes to the window's ax_action callback
