# Builds the Objective-C shim (agent A). Incremental (make timestamps). Invoked by native/build.sh.
ROOT := $(abspath $(dir $(lastword $(MAKEFILE_LIST)))/..)
OUT := $(ROOT)/artifacts/native
OBJ := $(OUT)/obj
SRC := $(ROOT)/native/src
INC := $(ROOT)/native/include
SHADERS := $(ROOT)/native/shaders/gpx.metal
MINOS := 14.0
CC := xcrun clang
CFLAGS := -arch arm64 -mmacosx-version-min=$(MINOS) -fobjc-arc -fmodules -O2 -g -Wall -Wextra -Wno-unused-parameter \
          -Wno-missing-field-initializers -Werror=return-type -Werror=incompatible-pointer-types -I$(INC) -I$(SRC)
FRAMEWORKS := -framework Cocoa -framework Metal -framework QuartzCore -framework CoreText -framework CoreGraphics -framework Foundation -framework ImageIO -framework UniformTypeIdentifiers -framework Carbon
SOURCES := $(wildcard $(SRC)/*.m)
OBJS := $(patsubst $(SRC)/%.m,$(OBJ)/%.o,$(SOURCES)) $(OBJ)/gpx_shaders_embed.o
HEADERS := $(wildcard $(INC)/*.h) $(wildcard $(SRC)/*.h)

all: $(OUT)/libgpx_native.a $(OUT)/libgpx_native.dylib

$(OBJ):
	mkdir -p $(OBJ)

$(OBJ)/%.o: $(SRC)/%.m $(HEADERS) | $(OBJ)
	$(CC) $(CFLAGS) -c $< -o $@

$(OBJ)/gpx.air: $(SHADERS) | $(OBJ)
	xcrun -sdk macosx metal -c -O3 -mmacosx-version-min=$(MINOS) -Wall -Werror $< -o $@

$(OBJ)/gpx.metallib: $(OBJ)/gpx.air
	xcrun -sdk macosx metallib $< -o $@

# Shader source copy with a trailing NUL (runtime-compile fallback).
$(OBJ)/gpx.metal.z: $(SHADERS) | $(OBJ)
	cat $< > $@ && printf '\0' >> $@

$(OBJ)/gpx_shaders_embed.s: $(OBJ)/gpx.metallib $(OBJ)/gpx.metal.z
	printf '.section __TEXT,__const\n.globl _gpx_metallib_data\n.globl _gpx_metallib_end\n.globl _gpx_metal_source\n.p2align 4\n_gpx_metallib_data:\n.incbin "%s"\n_gpx_metallib_end:\n.byte 0\n.p2align 4\n_gpx_metal_source:\n.incbin "%s"\n' '$(OBJ)/gpx.metallib' '$(OBJ)/gpx.metal.z' > $@

$(OBJ)/gpx_shaders_embed.o: $(OBJ)/gpx_shaders_embed.s
	$(CC) -arch arm64 -mmacosx-version-min=$(MINOS) -c $< -o $@

$(OUT)/libgpx_native.a: $(OBJS)
	rm -f $@ && xcrun libtool -static -o $@ $(OBJS)

$(OUT)/libgpx_native.dylib: $(OBJS)
	$(CC) -arch arm64 -mmacosx-version-min=$(MINOS) -dynamiclib -install_name @rpath/libgpx_native.dylib $(OBJS) $(FRAMEWORKS) -o $@

clean:
	rm -rf $(OBJ) $(OUT)/libgpx_native.a $(OUT)/libgpx_native.dylib

.PHONY: all clean
