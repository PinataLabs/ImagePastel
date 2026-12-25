# Copyright (c) PinataLabs.
# Licensed under the Apache License, Version 2.0.
#
# Writes the hand-built files of the clamped_gradient directory into the current directory: Modular images of 12 x 12
# 8-bit RGB pixels with the samples of a .ppm file of the same name, coded with one MA tree each. Many samples are far
# outside 8 bits (a decoder clamps them to 0 or 255), so that W + N - NW leaves the 32-bit range. The histograms have
# codes of different lengths, so a decoder that picks a wrong context loses its place.
#
# "gradient" below is the property W + N - NW. The writer clamps it for the channels whose tree tests nothing else and
# has only plain gradient leaves, as djxl 0.12.0 was found to read it, and wraps it at 32 bits for the others.

import random

SIDE = 12
CHANNELS = 3
CHANNEL, GROUP, ROW, GRADIENT = 0, 1, 2, 9
ZERO, WEST, PLAIN = 0, 1, 5  # predictors
CODE_ORDER = [1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15]


class Bits:
    def __init__(self):
        self.value = 0
        self.count = 0

    def add(self, *fields):
        for count, value in fields:
            assert 0 <= value < 1 << count
            self.value |= value << self.count
            self.count += count

    def bytes(self):
        return self.value.to_bytes((self.count + 7) // 8, "little")


def wrap(value):
    return (value + 2**31) % 2**32 - 2**31


def pack_signed(value):
    return 2 * value if value >= 0 else -2 * value - 1


def token(value):
    """A hybrid integer with split exponent 0: token, number of raw bits, raw bits."""
    bits = value.bit_length()
    return (0, 0, 0) if value == 0 else (bits, bits - 1, value - (1 << (bits - 1)))


class Histograms:
    """Prefix codes for at most 8 clusters of contexts. The code of a cluster is up to 3 bits longer than it must be."""

    def __init__(self, out, contexts, values, longer_codes):
        clusters = min(contexts, 8)
        self.clusters = clusters
        used = [{token(v)[0] for c, v in values if c % clusters == i} or {0} for i in range(clusters)]
        self.lengths = [0 if len(u) == 1 else max(u).bit_length() + (i % 4 if longer_codes else 0) for i, u in enumerate(used)]
        out.add((1, 0))  # no LZ77
        if contexts > 1:
            index_bits = (clusters - 1).bit_length()
            out.add((1, 1), (2, index_bits), *((index_bits, i % clusters) for i in range(contexts)))
        out.add((1, 1), *((4, 0) for _ in range(clusters)))
        for u, length in zip(used, self.lengths):
            write_alphabet_size(out, 1 << length if length else max(u) + 1)
        for u, length in zip(used, self.lengths):
            if length:
                out.add((2, 0), *((2, int(o == length)) for o in CODE_ORDER))
            elif max(u) > 0:
                out.add((2, 1), (2, 0), (max(u).bit_length(), max(u)))

    def write(self, out, values):
        for context, value in values:
            symbol, bits, raw = token(value)
            length = self.lengths[context % self.clusters]
            out.add(*((1, symbol >> i & 1) for i in reversed(range(length))), (bits, raw))


def write_alphabet_size(out, size):
    if size == 1:
        out.add((1, 0))
    else:
        bits = (size - 1).bit_length() - 1
        out.add((1, 1), (4, bits), (bits, size - 1 - (1 << bits)))


def leaf(predictor=PLAIN, offset=0, multiplier=1):
    return ("leaf", predictor, offset, multiplier)


def split(prop, value, above, not_above):
    return ("split", prop, value, above, not_above)


def breadth_first(tree):
    nodes = [tree]
    for node in nodes:
        if node[0] == "split":
            nodes += node[3:]
    return nodes


def is_clamped(node, channel):
    if node[0] == "leaf":
        return node == leaf()
    _, prop, value, above, not_above = node
    if prop in (CHANNEL, GROUP):
        return is_clamped(above if (channel if prop == CHANNEL else 0) > value else not_above, channel)
    return prop == GRADIENT and -8193 <= value <= 8190 and is_clamped(above, channel) and is_clamped(not_above, channel)


def residuals(tree, image):
    leaves = [id(n) for n in breadth_first(tree) if n[0] == "leaf"]
    values = []
    for channel, rows in enumerate(image):
        clamped = is_clamped(tree, channel)
        for y, row in enumerate(rows):
            for x, sample in enumerate(row):
                west = row[x - 1] if x else rows[y - 1][0] if y else 0
                north = rows[y - 1][x] if y else west
                north_west = rows[y - 1][x - 1] if x and y else west
                gradient = west + north - north_west
                clamped_prediction = max(min(west, north), min(max(west, north), gradient))
                gradient = max(-8192, min(8191, gradient)) if clamped else wrap(gradient)
                node = tree
                while node[0] == "split":
                    prop = {CHANNEL: channel, GROUP: 0, ROW: y, GRADIENT: gradient}[node[1]]
                    node = node[3] if prop > node[2] else node[4]
                prediction = {ZERO: 0, WEST: west, PLAIN: clamped_prediction}[node[1]] + node[2]
                difference = wrap(sample - prediction)
                assert difference % node[3] == 0
                values.append((leaves.index(id(node)), pack_signed(difference // node[3])))
    return len(leaves), values


def codestream(tree, image):
    # Signature; size; RGB, 8 bits, no extra channels, original colour space; default transforms.
    head = Bits()
    head.add((16, 0x0AFF), (1, 0), (2, 0), (9, SIDE - 1), (3, 0), (2, 0), (9, SIDE - 1))
    head.add((1, 0), (1, 0), (1, 0), (2, 0), (1, 1), (2, 0), (1, 0), (1, 1), (2, 0), (1, 1))

    # The last frame: Modular, one section, no filters.
    frame = Bits()
    frame.add((1, 0), (2, 0), (1, 1), (2, 0), (1, 0), (2, 0), (2, 3), (2, 0), (1, 0), (2, 0), (1, 1), (2, 0))
    frame.add((1, 0), (1, 0), (2, 0), (2, 0), (2, 0), (1, 0))

    section = Bits()
    section.add((1, 1), (1, 1))  # default DC quantization, a global tree
    values = []
    for node in breadth_first(tree):
        if node[0] == "split":
            values += [(1, node[1] + 1), (0, pack_signed(node[2]))]
        else:
            shift = (node[3] & -node[3]).bit_length() - 1
            values += [(1, 0), (2, node[1]), (3, pack_signed(node[2])), (4, shift), (5, (node[3] >> shift) - 1)]
    Histograms(section, 6, values, longer_codes=False).write(section, values)
    leaves, values = residuals(tree, image)
    histograms = Histograms(section, leaves, values, longer_codes=True)
    section.add((1, 1), (1, 1), (2, 0))  # group header: the global tree, default weighted predictor, no transforms
    histograms.write(section, values)
    size = len(section.bytes())
    frame.count = (frame.count + 7) // 8 * 8
    frame.add(*(((2, 0), (10, size)) if size < 1024 else ((2, 1), (14, size - 1024))))
    return head.bytes() + frame.bytes() + section.bytes()


def random_image():
    def sample():
        return random.choice([
            random.randint(0, 255), random.randint(0, 255), random.randint(0, 255),
            random.randint(-(2**31), 2**31 - 1), 2**31 - 1 - random.randint(0, 9), -(2**31) + random.randint(0, 9),
            random.choice([-9000, -8194, -8193, -8192, 8190, 8191, 8192, 9000])])
    return [[[sample() for _ in range(SIDE)] for _ in range(SIDE)] for _ in range(CHANNELS)]


def gradient_tree(low, high, above=None):
    # Each leaf must be an object of its own, as residuals() tells them apart by identity.
    return split(GRADIENT, 0, split(GRADIENT, high, above or leaf(), leaf()), split(GRADIENT, low, leaf(), leaf()))


def many_nodes():
    """More nodes than half the samples of a channel, so that this library shares the tree among the channels. The
    offset, below every other split, rules out the clamping in channel 1 only."""
    tree = split(CHANNEL, 0, split(CHANNEL, 1, leaf(), leaf(offset=3)), leaf())
    for value in range(100, 6100, 100):
        tree = split(GRADIENT, value, leaf(), split(GRADIENT, -value, tree, leaf()))
    return tree


FILES = {
    # Clamped.
    "gradient_only": gradient_tree(-100, 100),
    "split_8190": gradient_tree(-100, 8190),
    "split_minus_8193": gradient_tree(-8193, 100),  # always above it when clamped
    "other_group_differs": split(GROUP, 0, leaf(WEST), gradient_tree(-100, 100)),
    # Wrapped.
    "split_8191": gradient_tree(-100, 8191),
    "split_minus_8194": gradient_tree(-8194, 100),
    "leaf_west": gradient_tree(-100, 100, leaf(WEST)),
    "leaf_offset": gradient_tree(-100, 100, leaf(offset=3)),
    "split_row": split(GRADIENT, 0, split(ROW, 5, leaf(), leaf()), split(GRADIENT, -100, leaf(), leaf())),
    # Clamped in channels 0 and 2, wrapped in channel 1.
    "channels_differ": split(CHANNEL, 0, split(CHANNEL, 1, gradient_tree(-100, 100), gradient_tree(-50, 8191)), gradient_tree(-9, 9)),
    "channels_differ_shared": many_nodes(),
}

for name, tree in FILES.items():
    random.seed(name)
    image = random_image()
    with open(name + ".jxl", "wb") as file:
        file.write(codestream(tree, image))
    with open(name + ".ppm", "wb") as file:
        pixels = [max(0, min(255, image[c][y][x])) for y in range(SIDE) for x in range(SIDE) for c in range(CHANNELS)]
        file.write(b"P6\n%d %d\n255\n" % (SIDE, SIDE) + bytes(pixels))
